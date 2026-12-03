// See LICENSE.txt for license information.

using System.IO;
using System.Text;
using VictorBush.Ego.NefsEdit.Services;
using VictorBush.Ego.NefsEdit.Utility;
using VictorBush.Ego.NefsEdit.Workspace;
using VictorBush.Ego.NefsLib.Item;
using WeifenLuo.WinFormsUI.Docking;

namespace VictorBush.Ego.NefsEdit.UI;

/// <summary>
/// Dock panel for previewing selected archive file contents (Text, Hex, and EGO LNGT).
/// </summary>
internal partial class ItemPreviewForm : DockContent
{
	private const int DefaultPreviewLimitBytes = 2 * 1024 * 1024;
	private const int LngPreviewLimitBytes = 32 * 1024 * 1024;
	private const int HexDumpLimitBytes = 128 * 1024;

	private readonly IUiService uiService;
	private readonly INefsEditWorkspace workspace;

	private CancellationTokenSource? loadCts;
	private NefsItem? currentItem;
	private byte[] currentBytes = [];
	private bool currentTruncated;
	private List<LngFileParser.LngEntry>? allLngEntries;
	private List<LngFileParser.LngEntry> filteredLngEntries = [];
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
		this.lngListView.VirtualListSize = 0;
		this.loadFullButton.Visible = false;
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
				ShowTextPanel();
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

		if (mode == PreviewMode.Auto)
		{
			if (isLng)
			{
				mode = PreviewMode.Lng;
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
					ShowTextPanel();
					return;
				}

				if (this.currentTruncated)
				{
					this.statusLabel.Text = $"{item.FileName} | {sizeText} | LNGT truncated, click 'Load Full'";
					this.textBox.Text = "LNGT file was truncated by preview size limit. Click 'Load Full' to parse all entries.";
					ShowTextPanel();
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
					ShowTextPanel();
					return;
				}
			}

			ApplyLngFilter();
			this.statusLabel.Text = $"{item.FileName} | {sizeText} | LNGT ({this.filteredLngEntries.Count:N0}/{this.allLngEntries.Count:N0} rows)";
			ShowLngPanel();
			return;
		}

		if (mode == PreviewMode.Text)
		{
			this.statusLabel.Text = $"{item.FileName} | {sizeText} | Text{truncText}";
			this.textBox.Text = DecodeTextForDisplay(bytes);
			this.textBox.SelectionStart = 0;
			this.textBox.SelectionLength = 0;
			ShowTextPanel();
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
		ShowTextPanel();
	}

	private void ShowTextPanel()
	{
		this.lngListView.Visible = false;
		this.textBox.Visible = true;
		this.wordWrapCheckBox.Visible = true;
	}

	private void ShowLngPanel()
	{
		this.textBox.Visible = false;
		this.wordWrapCheckBox.Visible = false;
		this.lngListView.Visible = true;
	}

	private void ApplyLngFilter()
	{
		if (this.allLngEntries == null)
		{
			this.filteredLngEntries = [];
			this.lngListView.VirtualListSize = 0;
			return;
		}

		var query = this.searchTextBox.Text.Trim();
		if (string.IsNullOrEmpty(query))
		{
			this.filteredLngEntries = this.allLngEntries;
		}
		else
		{
			this.filteredLngEntries = this.allLngEntries
				.Where(e => e.Key.Contains(query, StringComparison.OrdinalIgnoreCase) ||
							e.Value.Contains(query, StringComparison.OrdinalIgnoreCase))
				.ToList();
		}

		this.lngListView.VirtualListSize = this.filteredLngEntries.Count;
		this.lngListView.Invalidate();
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
			// Check there are no NUL bytes in sample (binary .manifest files have NULs)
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

	private static string DecodeTextForDisplay(byte[] bytes)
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
		// Normalize lone LF to CRLF for WinForms TextBox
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
			ApplyLngFilter();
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

	private async void LoadFullButton_Click(object? sender, EventArgs e)
	{
		if (this.currentItem != null)
		{
			await LoadPreviewAsync(this.currentItem, fullLoad: true);
		}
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
