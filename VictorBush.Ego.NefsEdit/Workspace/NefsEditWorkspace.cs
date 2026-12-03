// See LICENSE.txt for license information.

using Microsoft.Extensions.Logging;
using System.IO;
using System.IO.Abstractions;
using System.Text;
using VictorBush.Ego.NefsEdit.Commands;
using VictorBush.Ego.NefsEdit.Services;
using VictorBush.Ego.NefsEdit.UI;
using VictorBush.Ego.NefsEdit.Utility;
using VictorBush.Ego.NefsLib;
using VictorBush.Ego.NefsLib.ArchiveSource;
using VictorBush.Ego.NefsLib.DataSource;
using VictorBush.Ego.NefsLib.IO;
using VictorBush.Ego.NefsLib.Item;
using VictorBush.Ego.NefsLib.Progress;
using VictorBush.Ego.NefsLib.Utility;

namespace VictorBush.Ego.NefsEdit.Workspace;

/// <summary>
/// Handles archive and item operations.
/// </summary>
internal class NefsEditWorkspace : INefsEditWorkspace
{
	private static readonly ILogger Log = LogHelper.GetLogger();

	private List<NefsItem> selectedItems = new List<NefsItem>();
	private readonly Dictionary<NefsItemId, (long Offset, uint TransformedSize, uint ExtractedSize)> originalFileExtents = new();

	/// <summary>
	/// Initializes a new instance of the <see cref="NefsEditWorkspace"/> class.
	/// </summary>
	/// <param name="fileSystem">The file system to use.</param>
	/// <param name="progressService">The progress service to use.</param>
	/// <param name="uiService">The UI service to use.</param>
	/// <param name="settingsService">The settings service to use.</param>
	/// <param name="nefsReader">The nefs reader to use.</param>
	/// <param name="nefsWriter">The nefs wrtier to use.</param>
	/// <param name="nefsTransformer">The nefs transformer to use.</param>
	/// <param name="exeHeaderFinder">The exe header finder.</param>
	public NefsEditWorkspace(
		IFileSystem fileSystem,
		IProgressService progressService,
		IUiService uiService,
		ISettingsService settingsService,
		INefsReader nefsReader,
		INefsWriter nefsWriter,
		INefsTransformer nefsTransformer,
		INefsExeHeaderFinder exeHeaderFinder)
	{
		FileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
		ProgressService = progressService ?? throw new ArgumentNullException(nameof(progressService));
		UiService = uiService ?? throw new ArgumentNullException(nameof(uiService));
		SettingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
		NefsReader = nefsReader ?? throw new ArgumentNullException(nameof(nefsReader));
		NefsWriter = nefsWriter ?? throw new ArgumentNullException(nameof(nefsWriter));
		NefsTransformer = nefsTransformer ?? throw new ArgumentNullException(nameof(nefsTransformer));
		ExeHeaderFinder = exeHeaderFinder;

		Archive = null;
		ArchiveSource = null;

		UndoBuffer = new UndoBuffer();
		UndoBuffer.CommandExecuted += (o, e) => CommandExecuted?.Invoke(o, e);
	}

	/// <inheritdoc/>
	public event EventHandler? ArchiveClosed;

	/// <inheritdoc/>
	public event EventHandler? ArchiveOpened;

	/// <inheritdoc/>
	public event EventHandler? ArchiveSaved;

	/// <inheritdoc/>
	public event EventHandler<NefsEditCommandEventArgs>? CommandExecuted;

	/// <inheritdoc/>
	public event EventHandler? SelectedItemsChanged;

	/// <inheritdoc/>
	public NefsArchive? Archive { get; private set; }

	/// <inheritdoc/>
	public bool ArchiveIsModified => UndoBuffer.IsModified;

	/// <inheritdoc/>
	public NefsArchiveSource? ArchiveSource { get; private set; }

	/// <inheritdoc/>
	public bool CanRedo => UndoBuffer.CanRedo;

	/// <inheritdoc/>
	public bool CanUndo => UndoBuffer.CanUndo;

	/// <inheritdoc/>
	public IFileSystem FileSystem { get; }

	/// <inheritdoc/>
	public INefsReader NefsReader { get; }

	/// <inheritdoc/>
	public INefsWriter NefsWriter { get; }

	/// <inheritdoc/>
	public IReadOnlyList<NefsItem> SelectedItems => this.selectedItems;

	private INefsTransformer NefsTransformer { get; }

	private INefsExeHeaderFinder ExeHeaderFinder { get; }

	private IProgressService ProgressService { get; }

	private ISettingsService SettingsService { get; }

	private IUiService UiService { get; }

	/// <summary>
	/// Gets the undo buffer.
	/// </summary>
	private UndoBuffer UndoBuffer { get; }

	/// <inheritdoc/>
	public async Task<bool> CloseArchiveAsync()
	{
		if (Archive is null)
		{
			// Nothing to close
			return true;
		}

		// Check if there are pending changes
		if (ArchiveIsModified)
		{
			var fileName = ArchiveSource!.FileName;
			var result = UiService.ShowMessageBox($"Save changes to {fileName}?", null, MessageBoxButtons.YesNoCancel);
			if (result == DialogResult.Cancel)
			{
				// Cancel, don't close
				return false;
			}
			else if (result == DialogResult.Yes)
			{
				// Save archive before closing
				if (!await SaveArchiveAsync())
				{
					// User canceled saving or save failed, so don't close
					return false;
				}
			}
		}

		Log.LogInformation("----------------------------");
		Log.LogInformation($"Closing archive: {ArchiveSource!.FilePath}.");

		// Close archive
		Archive = null;
		ArchiveSource = null;
		this.originalFileExtents.Clear();
		UndoBuffer.Reset();
		SelectItems(Enumerable.Empty<NefsItem>());

		// Notify archive closed
		ArchiveClosed?.Invoke(this, EventArgs.Empty);

		Log.LogInformation($"Archive closed.");

		return true;
	}

	/// <inheritdoc/>
	public void Execute(INefsEditCommand command)
	{
		UndoBuffer.Execute(command);
	}

	/// <inheritdoc/>
	public async Task<(byte[] Bytes, bool Truncated)> ReadItemPreviewBytesAsync(NefsItem item, int maxBytes, CancellationToken cancellationToken)
	{
		if (Archive == null || item.Type != NefsItemType.File || maxBytes <= 0)
		{
			return ([], false);
		}

		var totalExtracted = item.DataSource.Size.ExtractedSize;
		if (totalExtracted == 0)
		{
			return ([], false);
		}

		var targetMax = Math.Min(totalExtracted, (uint)maxBytes);
		var chunks = item.DataSource.Size.Chunks;

		using var inputStream = FileSystem.OpenRead(item.DataSource);
		inputStream.Seek(item.DataSource.Offset, SeekOrigin.Begin);

		if (!item.DataSource.IsTransformed || chunks.Count == 0)
		{
			var buffer = new byte[targetMax];
			var readTotal = 0;
			while (readTotal < buffer.Length)
			{
				var read = await inputStream.ReadAsync(buffer.AsMemory(readTotal), cancellationToken).ConfigureAwait(false);
				if (read == 0)
				{
					break;
				}

				readTotal += read;
			}

			if (readTotal < buffer.Length)
			{
				Array.Resize(ref buffer, readTotal);
			}

			return (buffer, totalExtracted > (uint)readTotal);
		}

		using var output = new MemoryStream((int)Math.Min(targetMax, 1024 * 1024));
		var bytesRemaining = totalExtracted;
		var progress = new NefsProgress(cancellationToken);

		for (var i = 0; i < chunks.Count && (uint)output.Length < targetMax; i++)
		{
			cancellationToken.ThrowIfCancellationRequested();
			var maxChunkOut = Math.Min(bytesRemaining, chunks[i].Transform.ChunkSize);
			var allowedOut = Math.Min(maxChunkOut, targetMax - (uint)output.Length);
			var written = await NefsTransformer.DetransformChunkAsync(inputStream, output, chunks[i], allowedOut, progress).ConfigureAwait(false);
			bytesRemaining -= maxChunkOut;
			if (written == 0)
			{
				break;
			}
		}

		return (output.ToArray(), totalExtracted > (uint)output.Length);
	}

	/// <inheritdoc/>
	public async Task<bool> ExtractItemsRawByDialogAsync(IReadOnlyList<NefsItem> items)
	{
		if (items == null || items.Count == 0 || Archive == null)
		{
			return false;
		}

		var extractionList = new List<(NefsItem Item, string FilePath)>();
		if (items.Count == 1 && items[0].Type == NefsItemType.File)
		{
			var item = items[0];
			var (result, outputFilePath) = UiService.ShowSaveFileDialog(item.FileName + ".raw", "All files (*.*)|*.*");
			if (result != DialogResult.OK)
			{
				return false;
			}

			extractionList.Add((item, outputFilePath));
		}
		else
		{
			var (result, outputDir) = UiService.ShowFolderBrowserDialog("Choose where to extract raw item bytes.");
			if (result != DialogResult.OK)
			{
				return false;
			}

			foreach (var item in items)
			{
				extractionList.AddRange(GetExtractionList(item, Archive.Items, outputDir));
			}
		}

		await ProgressService.RunModalTaskAsync(p => Task.Run(async () =>
		{
			using var t = p.BeginTask(1.0f);
			Log.LogInformation("----------------------------");
			Log.LogInformation($"Extracting {extractionList.Count} raw items...");

			for (var i = 0; i < extractionList.Count; i++)
			{
				var (item, filePath) = extractionList[i];
				using var st = p.BeginSubTask(1.0f / extractionList.Count, $"({i + 1}/{extractionList.Count}) Extracting raw '{item.FileName}'...");
				try
				{
					var dir = Path.GetDirectoryName(filePath);
					if (!string.IsNullOrEmpty(dir) && !FileSystem.Directory.Exists(dir))
					{
						FileSystem.Directory.CreateDirectory(dir);
					}

					using var input = FileSystem.OpenRead(item.DataSource);
					input.Seek(item.DataSource.Offset, SeekOrigin.Begin);
					using var output = FileSystem.File.Open(filePath, FileMode.Create, FileAccess.Write, FileShare.None);
					await input.CopyPartialAsync(output, item.DataSource.Size.TransformedSize, p.CancellationToken).ConfigureAwait(false);
				}
				catch (Exception ex)
				{
					Log.LogError(ex, $"Failed to extract raw item {item.FileName}.");
				}
			}

			Log.LogInformation("Raw extraction complete.");
		}));

		return true;
	}

	/// <inheritdoc/>
	public async Task<bool> ExportHeadlessPatchByDialogAsync()
	{
		if (Archive == null || ArchiveSource is not HeadlessSource headlessSource)
		{
			UiService.ShowMessageBox("16-byte patch export is available for open executable-header archives (e.g. game.dat).", icon: MessageBoxIcon.Information);
			return false;
		}

		var (result, outPath) = UiService.ShowSaveFileDialog("game_dat_patch.json", "JSON files (*.json)|*.json");
		if (result != DialogResult.OK)
		{
			return false;
		}

		var exported = false;
		await ProgressService.RunModalTaskAsync(p => Task.Run(async () =>
		{
			try
			{
				using var t = p.BeginTask(1.0f, "Generating 16-byte patch JSON");
				var regions = await PrepareHeadlessReplacementsAsync(p).ConfigureAwait(false);
				if (regions.Count == 0)
				{
					UiService.ShowMessageBox("No modified files to export.", icon: MessageBoxIcon.Information);
					return;
				}

				string origSha;
				string patchedSha;
				List<HeadlessPatchUtility.PatchBlock> blocks;

				using (var origStream = FileSystem.File.OpenRead(headlessSource.DataFilePath))
				{
					blocks = HeadlessPatchUtility.Compute16ByteDiffBlocks(origStream, regions);
					origSha = HeadlessPatchUtility.ComputeSha256(origStream);
				}

				var tempCopy = Path.Combine(Path.GetTempPath(), $"nefsedit-patch-{Guid.NewGuid():N}.dat");
				try
				{
					FileSystem.File.Copy(headlessSource.DataFilePath, tempCopy, true);
					using (var patchStream = FileSystem.File.Open(tempCopy, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
					{
						foreach (var region in regions)
						{
							patchStream.Seek(region.EntryOffset, SeekOrigin.Begin);
							await patchStream.WriteAsync(region.NewBytes, p.CancellationToken).ConfigureAwait(false);
						}

						patchedSha = HeadlessPatchUtility.ComputeSha256(patchStream);
					}
				}
				finally
				{
					if (FileSystem.File.Exists(tempCopy))
					{
						FileSystem.File.Delete(tempCopy);
					}
				}

				var json = HeadlessPatchUtility.FormatPatchJson(origSha, patchedSha, blocks);
				await FileSystem.File.WriteAllTextAsync(outPath, json, p.CancellationToken).ConfigureAwait(false);
				exported = true;
				Log.LogInformation($"Exported {blocks.Count} 16-byte patch block(s) to {outPath}.");
			}
			catch (Exception ex)
			{
				Log.LogError(ex, $"Failed to export patch JSON to {outPath}.");
				UiService.ShowMessageBox($"Failed to export patch JSON:\r\n{ex.Message}", icon: MessageBoxIcon.Error);
			}
		}));

		return exported;
	}

	/// <inheritdoc/>
	public async Task<bool> ExportModPackageByDialogAsync()
	{
		if (Archive == null || ArchiveSource is not HeadlessSource headlessSource)
		{
			UiService.ShowMessageBox("Mod package export is available for open executable-header archives (e.g. game.dat).", icon: MessageBoxIcon.Information);
			return false;
		}

		var replacedItems = Archive.Items.EnumerateById()
			.Where(i => i.Type == NefsItemType.File && i.State == NefsItemState.Replaced)
			.ToList();
		if (replacedItems.Count == 0)
		{
			UiService.ShowMessageBox("No replaced files to export.", icon: MessageBoxIcon.Information);
			return false;
		}

		var replacedLngs = replacedItems
			.Where(i => i.FileName.EndsWith(".lng", StringComparison.OrdinalIgnoreCase))
			.ToList();
		var skuItem = Archive.Items.EnumerateById().FirstOrDefault(i =>
			i.Type == NefsItemType.File &&
			Archive.Items.GetItemFilePath(i.Id).Replace('\\', '/').Equals("system/config_sku.xml", StringComparison.OrdinalIgnoreCase));

		string? sourceSku = null;
		if (replacedLngs.Count > 0 && skuItem != null)
		{
			if (skuItem.State != NefsItemState.Replaced)
			{
				var (skuBytes, truncated) = await ReadItemPreviewBytesAsync(skuItem, int.MaxValue, CancellationToken.None).ConfigureAwait(true);
				if (!truncated)
				{
					sourceSku = ModPackageExporter.TryReadProductName(skuBytes);
				}
			}

			if (string.IsNullOrEmpty(sourceSku))
			{
				var relPath = Archive.Items.GetItemFilePath(replacedLngs[0].Id).Replace('\\', '/');
				var parts = relPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
				if (parts.Length >= 2)
				{
					sourceSku = parts[^2];
				}
			}
		}

		using var dlg = new ExportModPackageForm(sourceSku, replacedLngs.Count);
		if (dlg.ShowDialog() != DialogResult.OK)
		{
			return false;
		}

		var outDir = dlg.OutputDirectory;
		var packageName = dlg.PackageName;
		var redirectLng = dlg.RedirectLngExternal && !string.IsNullOrEmpty(sourceSku) && skuItem != null;
		var targetSku = dlg.TargetSku;
		var aliasEngJap = dlg.AliasEngAndJap;

		var exported = false;
		await ProgressService.RunModalTaskAsync(p => Task.Run(async () =>
		{
			try
			{
				using var t = p.BeginTask(1.0f, "Building mod package");
				FileSystem.Directory.CreateDirectory(outDir);

				var looseFiles = new List<ModPackageExporter.LooseFileEntry>();
				var skipItemIds = new HashSet<NefsItemId>();

				if (redirectLng)
				{
					var seenLngNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
					foreach (var lngItem in replacedLngs)
					{
						skipItemIds.Add(lngItem.Id);
						if (!seenLngNames.Add(lngItem.FileName))
						{
							continue;
						}

						var targetNames = new List<string> { lngItem.FileName };
						if (aliasEngJap && replacedLngs.Count == 1)
						{
							if (!targetNames.Contains("language_eng.lng", StringComparer.OrdinalIgnoreCase))
							{
								targetNames.Add("language_eng.lng");
							}

							if (!targetNames.Contains("language_jap.lng", StringComparer.OrdinalIgnoreCase))
							{
								targetNames.Add("language_jap.lng");
							}
						}

						foreach (var name in targetNames)
						{
							var relTarget = Path.Combine("localisation", targetSku, name);
							var relSource = Path.Combine("payload", relTarget);
							var fullDst = Path.Combine(outDir, relSource);
							var dstDir = Path.GetDirectoryName(fullDst);
							if (!string.IsNullOrEmpty(dstDir))
							{
								FileSystem.Directory.CreateDirectory(dstDir);
							}

							using (var src = FileSystem.OpenRead(lngItem.DataSource))
							using (var dst = FileSystem.File.Open(fullDst, FileMode.Create, FileAccess.Write, FileShare.None))
							{
								src.Seek(lngItem.DataSource.Offset, SeekOrigin.Begin);
								await src.CopyPartialAsync(dst, lngItem.DataSource.Size.ExtractedSize, p.CancellationToken).ConfigureAwait(false);
							}

							var sha = ModPackageExporter.ComputeSha256File(fullDst);
							looseFiles.Add(new ModPackageExporter.LooseFileEntry(relSource, relTarget, sha));
						}
					}
				}

				var regions = await PrepareHeadlessReplacementsAsync(p, skipItemIds).ConfigureAwait(false);

				if (redirectLng && skuItem != null && skuItem.State != NefsItemState.Replaced)
				{
					var (rawSkuBytes, truncated) = await ReadItemPreviewBytesAsync(skuItem, int.MaxValue, p.CancellationToken).ConfigureAwait(false);
					if (truncated)
					{
						throw new InvalidDataException("system/config_sku.xml could not be read completely.");
					}

					var patchedSkuPlain = ModPackageExporter.PatchConfigSkuBytes(rawSkuBytes, sourceSku!, targetSku);
					byte[] patchedSkuTransformed;
					if (skuItem.Transform == null)
					{
						patchedSkuTransformed = patchedSkuPlain;
					}
					else
					{
						using var plainStream = new MemoryStream(patchedSkuPlain);
						using var outMs = new MemoryStream();
						await NefsTransformer.TransformAsync(plainStream, 0, (uint)patchedSkuPlain.Length, outMs, 0, skuItem.Transform, p).ConfigureAwait(false);
						patchedSkuTransformed = outMs.ToArray();
					}

					if (!this.originalFileExtents.TryGetValue(skuItem.Id, out var skuOrig))
					{
						throw new InvalidOperationException("Original extent missing for system/config_sku.xml.");
					}

					if ((uint)patchedSkuTransformed.Length > skuOrig.TransformedSize)
					{
						throw new InvalidOperationException("Patched system/config_sku.xml exceeds original slot size.");
					}

					regions.Add(new HeadlessPatchUtility.ReplacementRegion("system/config_sku.xml", skuOrig.Offset, patchedSkuTransformed));
				}

				string origSha;
				string patchedSha;
				List<HeadlessPatchUtility.PatchBlock> blocks;

				using (var origStream = FileSystem.File.OpenRead(headlessSource.DataFilePath))
				{
					blocks = HeadlessPatchUtility.Compute16ByteDiffBlocks(origStream, regions);
					origSha = HeadlessPatchUtility.ComputeSha256(origStream);
				}

				var tempCopy = Path.Combine(Path.GetTempPath(), $"nefsedit-pkg-{Guid.NewGuid():N}.dat");
				try
				{
					FileSystem.File.Copy(headlessSource.DataFilePath, tempCopy, true);
					using (var patchStream = FileSystem.File.Open(tempCopy, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
					{
						foreach (var region in regions)
						{
							patchStream.Seek(region.EntryOffset, SeekOrigin.Begin);
							await patchStream.WriteAsync(region.NewBytes, p.CancellationToken).ConfigureAwait(false);
						}

						patchedSha = HeadlessPatchUtility.ComputeSha256(patchStream);
					}
				}
				finally
				{
					if (FileSystem.File.Exists(tempCopy))
					{
						FileSystem.File.Delete(tempCopy);
					}
				}

				var patchJsonPath = Path.Combine(outDir, "patch.json");
				var json = ModPackageExporter.FormatModPackageJson(packageName, origSha, patchedSha, blocks, looseFiles);
				await FileSystem.File.WriteAllTextAsync(patchJsonPath, json, Encoding.UTF8, p.CancellationToken).ConfigureAwait(false);

				var patcherPath = Path.Combine(outDir, "NefsModPatcher.exe");
				ModPackageExporter.WritePatcherExecutable(patcherPath);

				var note = blocks.Count == 0 && redirectLng
					? $"\r\n\r\nNote: game.dat already uses '{targetSku}', so 0 game.dat block patches were needed. To generate a patch for unpatched games, export from an original game.dat."
					: "";

				exported = true;
				Log.LogInformation($"Exported mod package to {outDir}: {blocks.Count} patch block(s), {looseFiles.Count} loose file(s).");
				UiService.ShowMessageBox(
					$"Mod package exported to:\r\n{outDir}\r\n\r\n" +
					$"- NefsModPatcher.exe\r\n- patch.json ({blocks.Count} 16-byte block(s))\r\n- {looseFiles.Count} loose file(s) in payload\\{note}",
					"Export Complete",
					MessageBoxButtons.OK,
					MessageBoxIcon.Information);
			}
			catch (Exception ex)
			{
				Log.LogError(ex, $"Failed to export mod package to {outDir}.");
				UiService.ShowMessageBox($"Failed to export mod package:\r\n{ex.Message}", icon: MessageBoxIcon.Error);
			}
		}));

		return exported;
	}

	/// <inheritdoc/>
	public async Task<bool> ExtractItemsByDialogAsync(IReadOnlyList<NefsItem> items)
	{
		if (items == null || items.Count == 0)
		{
			UiService.ShowMessageBox("No items selected to selected.");
			return false;
		}

		if (Archive == null)
		{
			UiService.ShowMessageBox("No archive opened.");
			return false;
		}

		// Build a list of files to extract (paired with the path where to extract them)
		var extractionList = new List<(NefsItem Item, string FilePath)>();

		// Show either a directory chooser or a save file dialog
		if (items.Count == 1 && items[0].Type == NefsItemType.File)
		{
			/*
			Extracting a single file
			*/
			var item = items[0];

			var (result, outputFilePath) = UiService.ShowSaveFileDialog(item.FileName);
			if (result != DialogResult.OK)
			{
				// User canceled the dialog box
				return false;
			}

			extractionList.Add((item, outputFilePath));
		}
		else
		{
			/*
			Extracting multiple items or a single directory, show folder browser dialog
			*/
			var (result, outputDir) = UiService.ShowFolderBrowserDialog("Choose where to extract the items to.");
			if (result != DialogResult.OK)
			{
				// User canceled the dialog box
				return false;
			}

			// Determine files to extract
			foreach (var item in items)
			{
				extractionList.AddRange(GetExtractionList(item, Archive.Items, outputDir));
			}
		}

		// Extract the files
		return await ExtractFilesAsync(extractionList);
	}

	/// <inheritdoc/>
	public async Task<bool> ExtractItemsByQuickExtractAsync(IReadOnlyList<NefsItem> items)
	{
		if (Archive is null)
		{
			Log.LogError("Cannot extract items because no archive is open.");
			return false;
		}

		// If the quick extract dir doesn't exist, have user choose one
		if (!FileSystem.Directory.Exists(SettingsService.QuickExtractDir))
		{
			if (!SettingsService.ChooseQuickExtractDir())
			{
				// User cancelled the directory selection
				return false;
			}
		}

		// Build a list of files to extract (paired with the path where to extract them)
		var extractionList = new List<(NefsItem Item, string FilePath)>();
		var baseDir = SettingsService.QuickExtractDir;

		foreach (var item in items)
		{
			// Use the full path in archive to determine where to extract within the quick extract dir. The quick
			// extract option preserves the structure of the nefs archive within the quick extract dir.
			var path = Archive.Items.GetItemFilePath(item.Id);
			var fullPath = Path.Combine(baseDir, path);
			var dir = Path.GetDirectoryName(fullPath) ?? "";
			extractionList.AddRange(GetExtractionList(item, Archive.Items, dir));
		}

		// Extract the files
		return await ExtractFilesAsync(extractionList);
	}

	/// <inheritdoc/>
	public async Task<bool> OpenArchiveAsync(NefsArchiveSource source)
	{
		// Close existing archive if needed
		if (Archive != null)
		{
			if (!await CloseArchiveAsync())
			{
				// User canceled close or close failed
				return false;
			}
		}

		switch (source)
		{
			case StandardSource standard:
				return await OpenStandardArchiveAsync(standard);

			case HeadlessSource gameDatSource:
				return await OpenGameDatArchiveAsync(gameDatSource);

			default:
				throw new ArgumentException("Unknown archive source type.");
		}
	}

	/// <inheritdoc/>
	public async Task<bool> OpenArchiveAsync(string filePath)
	{
		var source = NefsArchiveSource.Standard(filePath);
		return await OpenArchiveAsync(source);
	}

	/// <inheritdoc/>
	public Task HandleCliArgs()
	{
		var args = Environment.GetCommandLineArgs();
		if (args.Length > 1)
		{
			return OpenArchiveAsync(args[1]);
		}

		return OpenArchiveByDialogAsync();
	}

	/// <inheritdoc/>
	public async Task<bool> OpenArchiveByDialogAsync()
	{
		var (result, source) = UiService.ShowNefsEditOpenFileDialog(SettingsService, ProgressService, NefsReader, ExeHeaderFinder);
		if (result != DialogResult.OK || source is null)
		{
			return false;
		}

		return await OpenArchiveAsync(source);
	}

	/// <inheritdoc/>
	public void Redo()
	{
		if (UndoBuffer.Redo())
		{
			Log.LogInformation("Redo executed.");
		}
	}

	/// <inheritdoc/>
	public bool ReplaceItemByDialog(NefsItem item)
	{
		if (Archive is null || item == null)
		{
			Log.LogError($"Cannot replace item. Item is null.");
			return false;
		}

		// Have user pick file
		(var result, var fileName) = UiService.ShowOpenFileDialog();
		if (result != DialogResult.OK)
		{
			return false;
		}

		// Check file exists
		if (!FileSystem.File.Exists(fileName))
		{
			Log.LogError($"Cannot replace item. Replacement file does not exist: {fileName}.");
			return false;
		}

		var fileSize = FileSystem.FileInfo.New(fileName).Length;
		var itemSize = new NefsItemSize((uint)fileSize);
		var newDataSource = new NefsFileDataSource(fileName, 0, itemSize, false);
		var cmd = new ReplaceFileDuplicatesCommand(Archive.Items.GetItemDuplicates(item.Id), newDataSource);
		UndoBuffer.Execute(cmd);
		return true;
	}

	/// <inheritdoc/>
	public bool ReplaceSeletedItemByDialog()
	{
		if (SelectedItems.Count == 0)
		{
			UiService.ShowMessageBox("No item selected to replace.");
			return false;
		}

		if (SelectedItems.Count > 1)
		{
			UiService.ShowMessageBox("Replacing multiple files not supported.");
			return false;
		}

		if (SelectedItems[0].Type == NefsItemType.Directory)
		{
			UiService.ShowMessageBox("Replacing directories not supported.");
			return false;
		}

		return ReplaceItemByDialog(SelectedItems[0]);
	}

	/// <inheritdoc/>
	public async Task<bool> SaveArchiveAsync()
	{
		// TODO : Forcing save-as for now.
		return await SaveArchiveByDialogAsync();
	}

	/// <inheritdoc/>
	public async Task<bool> SaveArchiveAsync(string destFilePath)
	{
		if (ArchiveSource is HeadlessSource headlessSource)
		{
			return await DoSaveHeadlessArchiveAsync(headlessSource, destFilePath);
		}

		return await DoSaveStandardArchiveAsync(destFilePath);
	}

	/// <inheritdoc/>
	public async Task<bool> SaveArchiveByDialogAsync()
	{
		if (Archive == null)
		{
			Log.LogError("Failed to save archive: no archive open.");
			return false;
		}

		var fileName = Path.GetFileName(Archive.Items.Volumes[0].FilePath);
		var fileExt = Path.GetExtension(fileName);
		var filter = $"*{fileExt}|*{fileExt}";

		var (result, path) = UiService.ShowSaveFileDialog(fileName, filter);
		if (result != DialogResult.OK)
		{
			return false;
		}

		if (ArchiveSource != null &&
			string.Equals(Path.GetFullPath(path), Path.GetFullPath(ArchiveSource.FilePath), StringComparison.OrdinalIgnoreCase))
		{
			var confirm = UiService.ShowMessageBox(
				$"You are about to overwrite the source archive directly:\r\n{path}\r\n\r\nMake sure you have a backup. Continue?",
				"Overwrite Archive?",
				MessageBoxButtons.YesNo,
				MessageBoxIcon.Warning);
			if (confirm != DialogResult.Yes)
			{
				return false;
			}
		}

		switch (ArchiveSource)
		{
			case StandardSource _:
				return await DoSaveStandardArchiveAsync(path);

			case HeadlessSource headlessSource:
				return await DoSaveHeadlessArchiveAsync(headlessSource, path);

			default:
				throw new ArgumentException("Unknown archive source type.");
		}
	}

	/// <inheritdoc/>
	public void SelectItem(NefsItem item)
	{
		SelectItems(new List<NefsItem> { item });
	}

	/// <inheritdoc/>
	public void SelectItems(IEnumerable<NefsItem> items)
	{
		this.selectedItems = new List<NefsItem>(items);
		SelectedItemsChanged?.Invoke(this, EventArgs.Empty);
	}

	/// <inheritdoc/>
	public void Undo()
	{
		if (UndoBuffer.Undo())
		{
			Log.LogInformation("Undo executed.");
		}
	}

	private async Task<bool> DoOpenArchiveAsync(NefsArchiveSource source)
	{
		var result = false;

		// Open archive
		await ProgressService.RunModalTaskAsync(p => Task.Run(async () =>
		{
			try
			{
				using (p.BeginTask(0.9f, "Reading archive"))
				{
					Archive = await NefsReader.ReadArchiveAsync(source, p);
					ArchiveSource = source;
					CaptureOriginalExtents(Archive);
				}

				using (p.BeginTask(0.1f, "Preparing UI"))
				{
					ArchiveOpened?.Invoke(this, EventArgs.Empty);
				}

				result = true;
				Log.LogInformation("Archive opened.");
			}
			catch (Exception ex)
			{
				Log.LogError(ex, $"Failed to open archive {source.FilePath}.");
			}
		}));

		return result;
	}

	private void CaptureOriginalExtents(NefsArchive archive)
	{
		this.originalFileExtents.Clear();
		foreach (var item in archive.Items.EnumerateById())
		{
			if (item.Type == NefsItemType.File)
			{
				this.originalFileExtents[item.Id] = (
					item.DataSource.Offset,
					item.DataSource.Size.TransformedSize,
					item.DataSource.Size.ExtractedSize);
			}
		}
	}

	private async Task<List<HeadlessPatchUtility.ReplacementRegion>> PrepareHeadlessReplacementsAsync(
		NefsProgress p,
		HashSet<NefsItemId>? skipItemIds = null)
	{
		if (Archive == null)
		{
			return [];
		}

		var regions = new List<HeadlessPatchUtility.ReplacementRegion>();
		var seenOffsets = new HashSet<long>();

		foreach (var item in Archive.Items.EnumerateById())
		{
			if (item.State == NefsItemState.None || item.Type == NefsItemType.Directory)
			{
				continue;
			}

			if (skipItemIds != null && skipItemIds.Contains(item.Id))
			{
				continue;
			}

			if (item.State is NefsItemState.Added or NefsItemState.Removed)
			{
				throw new InvalidOperationException(
					"Adding or removing files is not supported for executable-header archives (EXE TOC cannot be modified).");
			}

			if (!this.originalFileExtents.TryGetValue(item.Id, out var orig))
			{
				throw new InvalidOperationException($"Original extent missing for '{item.FileName}'.");
			}

			if (!seenOffsets.Add(orig.Offset))
			{
				continue;
			}

			byte[] newBytes;
			if (item.DataSource.IsTransformed || item.Transform == null)
			{
				using var src = FileSystem.OpenRead(item.DataSource);
				src.Seek(item.DataSource.Offset, SeekOrigin.Begin);
				newBytes = new byte[item.DataSource.Size.TransformedSize];
				await src.ReadExactlyAsync(newBytes, p.CancellationToken).ConfigureAwait(false);
			}
			else
			{
				using var src = FileSystem.OpenRead(item.DataSource);
				using var ms = new MemoryStream();
				await NefsTransformer.TransformAsync(
					src,
					item.DataSource.Offset,
					item.DataSource.Size.ExtractedSize,
					ms,
					0,
					item.Transform,
					p).ConfigureAwait(false);
				newBytes = ms.ToArray();
			}

			if ((uint)newBytes.Length > orig.TransformedSize)
			{
				var itemPath = Archive.Items.GetItemFilePath(item.Id);
				throw new InvalidOperationException(
					$"Transformed size of '{itemPath}' ({newBytes.Length:N0} B) exceeds original slot ({orig.TransformedSize:N0} B) in archive.");
			}

			if (item.Transform?.IsZlibCompressed != true && item.DataSource.Size.ExtractedSize != orig.ExtractedSize)
			{
				Log.LogWarning(
					$"Item '{item.FileName}' extracted size ({item.DataSource.Size.ExtractedSize:N0} B) differs from EXE header size ({orig.ExtractedSize:N0} B).");
			}

			var fullPath = Archive.Items.GetItemFilePath(item.Id);
			regions.Add(new HeadlessPatchUtility.ReplacementRegion(fullPath, orig.Offset, newBytes));
		}

		return regions;
	}

	private async Task<bool> DoSaveHeadlessArchiveAsync(HeadlessSource headlessSource, string destFilePath)
	{
		if (Archive == null)
		{
			Log.LogError("Failed to save archive: no archive open.");
			return false;
		}

		Log.LogInformation("----------------------------");
		Log.LogInformation($"Writing in-place headless archive: {destFilePath}.");
		var result = false;

		await ProgressService.RunModalTaskAsync(p => Task.Run(async () =>
		{
			using var tt = p.BeginTask(1.0f);
			try
			{
				var regions = await PrepareHeadlessReplacementsAsync(p).ConfigureAwait(false);
				var tempFile = Path.Combine(
					Path.GetDirectoryName(destFilePath) ?? Path.GetTempPath(),
					$".nefsedit-save-{Guid.NewGuid():N}.tmp");

				try
				{
					FileSystem.File.Copy(headlessSource.DataFilePath, tempFile, true);
					using (var stream = FileSystem.File.Open(tempFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
					{
						foreach (var region in regions)
						{
							stream.Seek(region.EntryOffset, SeekOrigin.Begin);
							await stream.WriteAsync(region.NewBytes, p.CancellationToken).ConfigureAwait(false);
						}

						await stream.FlushAsync(p.CancellationToken).ConfigureAwait(false);
					}

					FileSystem.File.Move(tempFile, destFilePath, true);
				}
				catch
				{
					if (FileSystem.File.Exists(tempFile))
					{
						FileSystem.File.Delete(tempFile);
					}

					throw;
				}

				var newSource = NefsArchiveSource.Headless(
					destFilePath,
					headlessSource.HeaderFilePath,
					headlessSource.PrimaryOffset,
					headlessSource.PrimarySize,
					headlessSource.SecondaryOffset,
					headlessSource.SecondarySize);

				Archive = await NefsReader.ReadArchiveAsync(newSource, p).ConfigureAwait(false);
				ArchiveSource = newSource;
				CaptureOriginalExtents(Archive);
				UndoBuffer.MarkAsSaved();

				ArchiveSaved?.Invoke(this, EventArgs.Empty);
				result = true;
				Log.LogInformation($"In-place archive saved ({regions.Count} replaced item(s)).");
			}
			catch (Exception ex)
			{
				Log.LogError(ex, $"Failed to save archive {destFilePath}.");
				UiService.ShowMessageBox($"Failed to save archive:\r\n{ex.Message}", icon: MessageBoxIcon.Error);
			}
		}));

		return result;
	}

	private async Task<bool> DoSaveStandardArchiveAsync(string filePath)
	{
		if (Archive == null)
		{
			Log.LogError("Failed to save archive: no archive open.");
			return false;
		}

		// Currently don't support saving encrypted archives
		if (Archive.Header.IsEncrypted)
		{
			UiService.ShowMessageBox("Saving encrypted archives is not supported.", icon: MessageBoxIcon.Error);
			return false;
		}

		if (Archive.Header.Volumes.Count > 1)
		{
			UiService.ShowMessageBox("Saving archives with 2+ volumes is not implemented.", icon: MessageBoxIcon.Error);
			return false;
		}

		Log.LogInformation("----------------------------");
		Log.LogInformation($"Writing archive: {filePath}.");
		var result = false;

		// Save archive
		await ProgressService.RunModalTaskAsync(p => Task.Run(async () =>
		{
			using (var tt = p.BeginTask(1.0f))
			{
				// Save archive
				try
				{
					var (archive, source) = await NefsWriter.WriteArchiveAsync(filePath, Archive, p);
					Archive = archive;
					ArchiveSource = source;
					CaptureOriginalExtents(Archive);
					UndoBuffer.MarkAsSaved();

					ArchiveSaved?.Invoke(this, EventArgs.Empty);
					result = true;

					Log.LogInformation($"Archive saved.");
				}
				catch (Exception ex)
				{
					Log.LogError($"Failed to saved archive {filePath}.\r\n{ex.Message}");
				}
			}
		}));

		return result;
	}

	private async Task<bool> ExtractFileAsync(NefsItem item, string outputFilePath, NefsProgress p)
	{
		try
		{
			// Create target directory if needed
			var dir = Path.GetDirectoryName(outputFilePath);
			if (!FileSystem.Directory.Exists(dir))
			{
				FileSystem.Directory.CreateDirectory(dir);
			}

			// Extract the file
			await NefsTransformer.DetransformAsync(
				item.DataSource,
				outputFilePath,
				0,
				p);

			return true;
		}
		catch (Exception ex)
		{
			Log.LogError(ex, $"Failed to extract item {item.FileName}.");
			return false;
		}
	}

	private async Task<bool> ExtractFilesAsync(IList<(NefsItem Item, string FilePath)> extractionList)
	{
		// Create progress dialog
		await ProgressService.RunModalTaskAsync(p => Task.Run(async () =>
		{
			var numToExtract = extractionList.Count;

			using (var t = p.BeginTask(1.0f))
			{
				Log.LogInformation("----------------------------");
				Log.LogInformation($"Extracting {numToExtract} items...");

				for (var i = 0; i < extractionList.Count; ++i)
				{
					var (item, filePath) = extractionList[i];

					using (var tt = p.BeginTask(1.0f / numToExtract, $"({i + 1}/{numToExtract}) Extracting '{item.FileName}'..."))
					{
						await ExtractFileAsync(item, filePath, p);
					}
				}

				Log.LogInformation("Extraction complete.");
			}
		}));

		return true;
	}

	/// <summary>
	/// Gets a list of files to be extracted. Each file is paired with an output path to where the content will be
	/// extracted. Directories are not included in the list, but they will be recursively processed for descendant files.
	/// </summary>
	/// <remarks>
	/// The purpose for this function is to provide a list of all files that will be extracted. This allows the progress
	/// reporting to be accurate (allows knowing the total number of items to be extracted before starting).
	/// </remarks>
	/// <param name="item">The item to get the extraction list for.</param>
	/// <param name="itemsList">The source <see cref="NefsItemList"/>.</param>
	/// <param name="outputDir">The output directory for this item.</param>
	/// <returns>The item and its output path.</returns>
	private IList<(NefsItem Item, string OutputPath)> GetExtractionList(
		NefsItem item,
		NefsItemList itemsList,
		string outputDir)
	{
		var path = Path.Combine(outputDir, item.FileName);
		if (item.Type is NefsItemType.File)
		{
			// Item is file, add self
			return [(item, path)];
		}

		// Item is directory, add children. Skip files that are duplicates
		var items = new List<(NefsItem, string)>();
		var children = itemsList.EnumerateItemChildren(item.Id)
			.Where(x => x.Type is NefsItemType.Directory || !x.IsDuplicate);
		foreach (var child in children)
		{
			items.AddRange(GetExtractionList(child, itemsList, path));
		}

		return items;
	}

	private async Task<bool> OpenGameDatArchiveAsync(HeadlessSource source)
	{
		Log.LogInformation("----------------------------");
		Log.LogInformation($"Opening archive:");
		Log.LogInformation($"Data file: {source.FilePath}");
		Log.LogInformation($"Header file: {source.HeaderFilePath}");
		Log.LogInformation($"Primary offset: {source.PrimaryOffset:X}");
		Log.LogInformation($"Primary size: {source.PrimarySize:X}");
		Log.LogInformation($"Secondary offset: {source.SecondaryOffset:X}");
		Log.LogInformation($"Secondary size: {source.SecondarySize:X}");

		if (!FileSystem.File.Exists(source.FilePath))
		{
			Log.LogError($"Data file not found: {source.FilePath}.");
			return false;
		}

		if (!FileSystem.File.Exists(source.HeaderFilePath))
		{
			Log.LogError($"Header file not found: {source.HeaderFilePath}.");
			return false;
		}

		return await DoOpenArchiveAsync(source);
	}

	private async Task<bool> OpenStandardArchiveAsync(StandardSource source)
	{
		Log.LogInformation("----------------------------");
		Log.LogInformation($"Opening archive: {source.FilePath}");

		if (!FileSystem.File.Exists(source.FilePath))
		{
			Log.LogError($"File not found: {source.FilePath}.");
			return false;
		}

		return await DoOpenArchiveAsync(source);
	}
}
