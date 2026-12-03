// See LICENSE.txt for license information.

using System.IO;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using VictorBush.Ego.NefsEdit.Services;
using VictorBush.Ego.NefsEdit.Utility;
using VictorBush.Ego.NefsEdit.Workspace;
using VictorBush.Ego.NefsLib.Item;
using WeifenLuo.WinFormsUI.Docking;

namespace VictorBush.Ego.NefsEdit.UI;

/// <summary>
/// Dock panel for previewing selected archive file contents (Text/XML, Hex, EGO LNGT, and ERPK headers).
/// </summary>
internal partial class ItemPreviewForm : DockContent
{
	private const int DefaultPreviewLimitBytes = 2 * 1024 * 1024;
	private const int LngPreviewLimitBytes = 32 * 1024 * 1024;
	private const int HexDumpLimitBytes = 128 * 1024;

	private static readonly JsonSerializerOptions JsonOptions = new()
	{
		WriteIndented = true,
	};

	private readonly IUiService uiService;
	private readonly INefsEditWorkspace workspace;

	private CancellationTokenSource? loadCts;
	private NefsItem? currentItem;
	private byte[] currentBytes = [];
	private bool currentTruncated;
	private List<LngFileParser.LngEntry>? allLngEntries;
	private List<LngFileParser.LngEntry> filteredLngEntries = [];
	private int lngSortColumn;
	private bool lngSortAscending = true;
	private int textSearchIndex;

	public ItemPreviewForm(INefsEditWorkspace workspace, IUiService uiService)
	{
		InitializeComponent();
		this.workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
		this.uiService = uiService ?? throw new ArgumentNullException(nameof(uiService));

		this.modeComboBox.SelectedIndex = 0; // Auto
		this.workspace.ArchiveClosed += OnWorkspaceArchiveClosed;
		this.workspace.ArchiveOpened += OnWorkspaceArchiveOpened;
		this.workspace.SelectedItemsChanged += OnWorkspaceSelectedItemsChanged;
	}

	private enum PreviewMode
	{
		Auto = 0,
		Text = 1,
		Hex = 2,
		Lng = 3,
		Erpk = 4,
	}

	private void OnWorkspaceArchiveClosed(object? sender, EventArgs e)
	{
		this.uiService.Dispatcher.Invoke(() => ClearPreview("No archive open."));
	}

	private void OnWorkspaceArchiveOpened(object? sender, EventArgs e)
	{
		this.uiService.Dispatcher.Invoke(() => ClearPreview("Select a file to preview."));
	}

	private void OnWorkspaceSelectedItemsChanged(object? sender, EventArgs e)
	{
		this.uiService.Dispatcher.Invoke(() =>
		{
			var item = this.workspace.SelectedItems.Count == 1 ? this.workspace.SelectedItems[0] : null;
			_ = LoadPreviewAsync(item, fullLoad: false);
		});
	}

	private void ClearPreview(string message)
	{
		this.loadCts?.Cancel();
		this.currentItem = null;
		this.currentBytes = [];
		this.currentTruncated = false;
		this.allLngEntries = null;
		this.filteredLngEntries = [];
		this.lngListView.VirtualListSize = 0;
		this.textBox.Text = "";
		this.statusLabel.Text = message;
		this.loadFullButton.Visible = false;
		this.exportLngButton.Visible = false;
	}

	private async Task LoadPreviewAsync(NefsItem? item, bool fullLoad)
	{
		this.loadCts?.Cancel();
		this.loadCts?.Dispose();
		this.loadCts = new CancellationTokenSource();
		var token = this.loadCts.Token;

		if (item == null || this.workspace.Archive == null)
		{
			ClearPreview("Select a file to preview.");
			return;
		}

		if (item.Type == NefsItemType.Directory)
		{
			ClearPreview($"Directory: {item.FileName}");
			return;
		}

		this.currentItem = item;
		this.allLngEntries = null;
		this.filteredLngEntries = [];
		this.lngSortColumn = 0;
		this.lngSortAscending = true;
		this.lngListView.VirtualListSize = 0;
		this.loadFullButton.Visible = false;
		this.exportLngButton.Visible = false;
		this.statusLabel.Text = $"Loading {item.FileName}...";
		this.textBox.Text = "";

		var isLngHint = Path.GetExtension(item.FileName).Equals(".lng", StringComparison.OrdinalIgnoreCase);
		var limit = fullLoad
			? int.MaxValue
			: (isLngHint ? LngPreviewLimitBytes : DefaultPreviewLimitBytes);

		try
		{
			var (bytes, truncated) = await Task.Run(
				() => this.workspace.ReadItemPreviewBytesAsync(item, limit, token),
				token);

			if (token.IsCancellationRequested || this.currentItem != item)
			{
				return;
			}

			this.currentBytes = bytes;
			this.currentTruncated = truncated;
			this.textSearchIndex = 0;
			RenderCurrentData();
		}
		catch (OperationCanceledException)
		{
			// Selection changed
		}
		catch (Exception ex)
		{
			if (!token.IsCancellationRequested)
			{
				this.statusLabel.Text = $"Preview error: {ex.Message}";
				this.textBox.Text = ex.ToString();
				ShowTextPanel(isTextMode: true);
			}
		}
	}

	private void RenderCurrentData()
	{
		if (this.currentItem == null)
		{
			return;
		}

		var item = this.currentItem;
		var bytes = this.currentBytes;
		var mode = (PreviewMode)Math.Max(0, this.modeComboBox.SelectedIndex);
		var isLng = LngFileParser.IsLngFile(bytes);
		var isErp = ErpFileParser.IsErpFile(bytes);

		if (mode == PreviewMode.Auto)
		{
			if (isLng)
			{
				mode = PreviewMode.Lng;
			}
			else if (isErp)
			{
				mode = PreviewMode.Erpk;
			}
			else if (LooksLikeText(bytes, item.FileName))
			{
				mode = PreviewMode.Text;
			}
			else
			{
				mode = PreviewMode.Hex;
			}
		}

		var sizeText = $"{item.DataSource.Size.ExtractedSize:N0} B";
		var truncText = this.currentTruncated ? $" (showing first {bytes.Length:N0} B)" : "";
		this.loadFullButton.Visible = this.currentTruncated;

		if (mode == PreviewMode.Lng)
		{
			if (this.allLngEntries == null)
			{
				if (!isLng)
				{
					this.statusLabel.Text = $"{item.FileName} | {sizeText} | Not an LNGT file";
					this.textBox.Text = "File does not have an LNGT header.";
					ShowTextPanel(isTextMode: false);
					return;
				}

				if (this.currentTruncated)
				{
					this.statusLabel.Text = $"{item.FileName} | {sizeText} | LNGT truncated, click 'Load Full'";
					this.textBox.Text = "LNGT file was truncated by preview size limit. Click 'Load Full' to parse all entries.";
					ShowTextPanel(isTextMode: false);
					return;
				}

				try
				{
					this.allLngEntries = LngFileParser.Parse(bytes);
				}
				catch (Exception ex)
				{
					this.statusLabel.Text = $"{item.FileName} | {sizeText} | LNGT parse error";
					this.textBox.Text = $"Failed to parse LNGT: {ex.Message}";
					ShowTextPanel(isTextMode: false);
					return;
				}
			}

			ApplyLngFilterAndSort();
			this.statusLabel.Text = $"{item.FileName} | {sizeText} | LNGT ({this.filteredLngEntries.Count:N0}/{this.allLngEntries.Count:N0} rows)";
			ShowLngPanel();
			return;
		}

		if (mode == PreviewMode.Erpk)
		{
			if (!isErp)
			{
				this.statusLabel.Text = $"{item.FileName} | {sizeText} | Not an ERPK file";
				this.textBox.Text = "File does not have an ERPK header.";
				ShowTextPanel(isTextMode: false);
				return;
			}

			try
			{
				var (dataOffset, resources) = ErpFileParser.ParseHeader(bytes);
				this.statusLabel.Text = $"{item.FileName} | {sizeText} | ERPK ({resources.Count} resources, data@0x{dataOffset:X})";
				this.textBox.Text = FormatErpkSummary(dataOffset, resources);
			}
			catch (Exception ex)
			{
				this.statusLabel.Text = $"{item.FileName} | {sizeText} | ERPK parse error";
				this.textBox.Text = $"Failed to parse ERPK header: {ex.Message}\r\n\r\n{FormatHexDump(bytes.AsSpan(0, Math.Min(bytes.Length, HexDumpLimitBytes)))}";
			}

			this.textBox.SelectionStart = 0;
			this.textBox.SelectionLength = 0;
			ShowTextPanel(isTextMode: true);
			return;
		}

		if (mode == PreviewMode.Text)
		{
			this.statusLabel.Text = $"{item.FileName} | {sizeText} | Text{truncText}";
			this.textBox.Text = DecodeTextForDisplay(bytes, this.prettyXmlCheckBox.Checked && !this.currentTruncated);
			this.textBox.SelectionStart = 0;
			this.textBox.SelectionLength = 0;
			ShowTextPanel(isTextMode: true);
			return;
		}

		// Hex mode
		var hexBytesLen = Math.Min(bytes.Length, HexDumpLimitBytes);
		var hexTrunc = hexBytesLen < (int)Math.Min(int.MaxValue, item.DataSource.Size.ExtractedSize)
			? $" (hex showing first {hexBytesLen:N0} B)"
			: "";
		this.statusLabel.Text = $"{item.FileName} | {sizeText} | Hex{hexTrunc}";
		this.textBox.Text = FormatHexDump(bytes.AsSpan(0, hexBytesLen));
		this.textBox.SelectionStart = 0;
		this.textBox.SelectionLength = 0;
		ShowTextPanel(isTextMode: false);
	}

	private void ShowTextPanel(bool isTextMode)
	{
		this.lngListView.Visible = false;
		this.exportLngButton.Visible = false;
		this.textBox.Visible = true;
		this.wordWrapCheckBox.Visible = isTextMode;
		this.prettyXmlCheckBox.Visible = isTextMode;
	}

	private void ShowLngPanel()
	{
		this.textBox.Visible = false;
		this.wordWrapCheckBox.Visible = false;
		this.prettyXmlCheckBox.Visible = false;
		this.exportLngButton.Visible = this.allLngEntries != null;
		this.lngListView.Visible = true;
	}

	private void ApplyLngFilterAndSort()
	{
		if (this.allLngEntries == null)
		{
			this.filteredLngEntries = [];
			this.lngListView.VirtualListSize = 0;
			return;
		}

		var query = this.searchTextBox.Text.Trim();
		IEnumerable<LngFileParser.LngEntry> rows = string.IsNullOrEmpty(query)
			? this.allLngEntries
			: this.allLngEntries.Where(e =>
				e.Key.Contains(query, StringComparison.OrdinalIgnoreCase) ||
				e.Value.Contains(query, StringComparison.OrdinalIgnoreCase));

		rows = (this.lngSortColumn, this.lngSortAscending) switch
		{
			(0, true) => rows.OrderBy(e => e.Index),
			(0, false) => rows.OrderByDescending(e => e.Index),
			(1, true) => rows.OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase),
			(1, false) => rows.OrderByDescending(e => e.Key, StringComparer.OrdinalIgnoreCase),
			(2, true) => rows.OrderBy(e => e.Value, StringComparer.OrdinalIgnoreCase),
			(2, false) => rows.OrderByDescending(e => e.Value, StringComparer.OrdinalIgnoreCase),
			_ => rows,
		};

		this.filteredLngEntries = rows.ToList();
		this.lngListView.VirtualListSize = this.filteredLngEntries.Count;
		this.lngListView.Invalidate();
	}

	private static string FormatErpkSummary(ulong dataOffset, IReadOnlyList<ErpFileParser.ErpResource> resources)
	{
		var sb = new StringBuilder();
		sb.AppendLine($"ERPK Resources: {resources.Count} (Data Offset: 0x{dataOffset:X})");
		sb.AppendLine(new string('-', 88));

		for (var i = 0; i < resources.Count; i++)
		{
			var res = resources[i];
			ulong totalUncomp = 0;
			ulong totalPacked = 0;
			foreach (var f in res.Fragments)
			{
				totalUncomp += f.UncompressedSize;
				totalPacked += f.PackedSize;
			}

			var fragDesc = string.Join(", ", res.Fragments.Select(f =>
				$"{f.Type}[comp=0x{f.CompressionType:X2}, {f.PackedSize:N0}->{f.UncompressedSize:N0}]"));
			sb.AppendLine($"[{i + 1,4}] {res.Name}");
			sb.AppendLine($"       Packed: {totalPacked:N0} B | Uncompressed: {totalUncomp:N0} B | {fragDesc}");
		}

		return sb.ToString();
	}

	private static bool LooksLikeText(ReadOnlySpan<byte> data, string fileName)
	{
		if (data.Length == 0)
		{
			return true;
		}

		var ext = Path.GetExtension(fileName).ToLowerInvariant();
		if (ext is ".xml" or ".txt" or ".json" or ".ini" or ".cfg" or ".csv" or ".lua" or ".manifest")
		{
			var sampleLen = Math.Min(data.Length, 4096);
			if (data.Slice(0, sampleLen).IndexOf((byte)0) < 0)
			{
				return true;
			}
		}

		var checkLen = Math.Min(data.Length, 4096);
		var controlCount = 0;
		for (var i = 0; i < checkLen; i++)
		{
			var b = data[i];
			if (b == 0)
			{
				return false;
			}

			if (b < 0x20 && b != (byte)'\t' && b != (byte)'\r' && b != (byte)'\n')
			{
				controlCount++;
			}
		}

		return controlCount * 20 < checkLen;
	}

	private static string DecodeTextForDisplay(byte[] bytes, bool formatXml)
	{
		if (bytes.Length == 0)
		{
			return "";
		}

		var offset = 0;
		if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
		{
			offset = 3;
		}

		var text = Encoding.UTF8.GetString(bytes, offset, bytes.Length - offset);
		if (formatXml)
		{
			var trimmed = text.TrimStart();
			if (trimmed.StartsWith('<'))
			{
				try
				{
					var doc = XDocument.Parse(text, LoadOptions.PreserveWhitespace);
					text = doc.Declaration != null
						? $"{doc.Declaration}{Environment.NewLine}{doc}"
						: doc.ToString();
				}
				catch
				{
					// Fall back to raw text if XML is incomplete or malformed
				}
			}
		}

		return text.Replace("\r\n", "\n").Replace("\n", "\r\n");
	}

	private static string FormatHexDump(ReadOnlySpan<byte> data)
	{
		if (data.Length == 0)
		{
			return "";
		}

		var rows = (data.Length + 15) / 16;
		var sb = new StringBuilder(rows * 78);
		for (var offset = 0; offset < data.Length; offset += 16)
		{
			sb.Append(offset.ToString("X8"));
			sb.Append("  ");

			var lineLen = Math.Min(16, data.Length - offset);
			for (var i = 0; i < 16; i++)
			{
				if (i == 8)
				{
					sb.Append(' ');
				}

				if (i < lineLen)
				{
					sb.Append(data[offset + i].ToString("X2"));
					sb.Append(' ');
				}
				else
				{
					sb.Append("   ");
				}
			}

			sb.Append(" |");
			for (var i = 0; i < lineLen; i++)
			{
				var b = data[offset + i];
				sb.Append(b >= 32 && b < 127 ? (char)b : '.');
			}

			sb.AppendLine("|");
		}

		return sb.ToString();
	}

	private void ModeComboBox_SelectedIndexChanged(object? sender, EventArgs e)
	{
		if (this.currentItem != null)
		{
			RenderCurrentData();
		}
	}

	private void SearchTextBox_TextChanged(object? sender, EventArgs e)
	{
		this.textSearchIndex = 0;
		if (this.lngListView.Visible && this.allLngEntries != null)
		{
			ApplyLngFilterAndSort();
			if (this.currentItem != null)
			{
				this.statusLabel.Text = $"{this.currentItem.FileName} | {this.currentItem.DataSource.Size.ExtractedSize:N0} B | LNGT ({this.filteredLngEntries.Count:N0}/{this.allLngEntries.Count:N0} rows)";
			}
		}
	}

	private void FindNextButton_Click(object? sender, EventArgs e)
	{
		if (!this.textBox.Visible || string.IsNullOrEmpty(this.searchTextBox.Text))
		{
			return;
		}

		var query = this.searchTextBox.Text;
		var text = this.textBox.Text;
		if (string.IsNullOrEmpty(text))
		{
			return;
		}

		var idx = text.IndexOf(query, Math.Min(this.textSearchIndex, text.Length), StringComparison.OrdinalIgnoreCase);
		if (idx < 0 && this.textSearchIndex > 0)
		{
			idx = text.IndexOf(query, 0, StringComparison.OrdinalIgnoreCase);
		}

		if (idx >= 0)
		{
			this.textBox.Focus();
			this.textBox.Select(idx, query.Length);
			this.textBox.ScrollToCaret();
			this.textSearchIndex = idx + query.Length;
		}
	}

	private void SearchTextBox_KeyDown(object? sender, KeyEventArgs e)
	{
		if (e.KeyCode == Keys.Enter)
		{
			e.SuppressKeyPress = true;
			FindNextButton_Click(sender, e);
		}
	}

	private void WordWrapCheckBox_CheckedChanged(object? sender, EventArgs e)
	{
		this.textBox.WordWrap = this.wordWrapCheckBox.Checked;
	}

	private void PrettyXmlCheckBox_CheckedChanged(object? sender, EventArgs e)
	{
		if (this.currentItem != null && this.textBox.Visible)
		{
			RenderCurrentData();
		}
	}

	private async void LoadFullButton_Click(object? sender, EventArgs e)
	{
		if (this.currentItem != null)
		{
			await LoadPreviewAsync(this.currentItem, fullLoad: true);
		}
	}

	private void ExportLngButton_Click(object? sender, EventArgs e)
	{
		if (this.allLngEntries == null || this.currentItem == null)
		{
			return;
		}

		var rowsToExport = this.filteredLngEntries.Count > 0 ? this.filteredLngEntries : this.allLngEntries;
		var defaultName = Path.GetFileNameWithoutExtension(this.currentItem.FileName) + ".tsv";
		var (result, outPath) = this.uiService.ShowSaveFileDialog(defaultName, "TSV files (*.tsv)|*.tsv|JSON files (*.json)|*.json");
		if (result != DialogResult.OK)
		{
			return;
		}

		if (Path.GetExtension(outPath).Equals(".json", StringComparison.OrdinalIgnoreCase))
		{
			var dict = new Dictionary<string, string>(rowsToExport.Count);
			foreach (var row in rowsToExport)
			{
				dict[row.Key] = row.Value;
			}

			var json = JsonSerializer.Serialize(dict, JsonOptions);
			File.WriteAllText(outPath, json, new UTF8Encoding(false));
		}
		else
		{
			using var writer = new StreamWriter(outPath, false, new UTF8Encoding(false));
			writer.WriteLine("Index\tKey\tText");
			foreach (var row in rowsToExport)
			{
				var escapedVal = row.Value
					.Replace("\r", "\\r")
					.Replace("\n", "\\n")
					.Replace("\t", "\\t");
				writer.WriteLine($"{row.Index}\t{row.Key}\t{escapedVal}");
			}
		}

		this.statusLabel.Text = $"Exported {rowsToExport.Count:N0} rows to {Path.GetFileName(outPath)}";
	}

	private void LngListView_ColumnClick(object? sender, ColumnClickEventArgs e)
	{
		if (this.lngSortColumn == e.Column)
		{
			this.lngSortAscending = !this.lngSortAscending;
		}
		else
		{
			this.lngSortColumn = e.Column;
			this.lngSortAscending = true;
		}

		ApplyLngFilterAndSort();
	}

	private void LngListView_RetrieveVirtualItem(object? sender, RetrieveVirtualItemEventArgs e)
	{
		if (e.ItemIndex < 0 || e.ItemIndex >= this.filteredLngEntries.Count)
		{
			e.Item = new ListViewItem(["", "", ""]);
			return;
		}

		var entry = this.filteredLngEntries[e.ItemIndex];
		e.Item = new ListViewItem([entry.Index.ToString(), entry.Key, entry.Value]);
	}

	private void LngListView_KeyDown(object? sender, KeyEventArgs e)
	{
		if (e.Control && e.KeyCode == Keys.C)
		{
			CopySelectedLngRows();
			e.SuppressKeyPress = true;
		}
	}

	private void LngListView_DoubleClick(object? sender, EventArgs e)
	{
		CopySelectedLngRows();
	}

	private void CopySelectedLngRows()
	{
		if (this.lngListView.SelectedIndices.Count == 0)
		{
			return;
		}

		var sb = new StringBuilder();
		foreach (int idx in this.lngListView.SelectedIndices)
		{
			if (idx >= 0 && idx < this.filteredLngEntries.Count)
			{
				var entry = this.filteredLngEntries[idx];
				sb.AppendLine($"{entry.Key}\t{entry.Value}");
			}
		}

		if (sb.Length > 0)
		{
			Clipboard.SetText(sb.ToString().TrimEnd());
		}
	}
}
