// See LICENSE.txt for license information.

using System.IO;
using System.Text;
using Microsoft.Extensions.Logging;
using VictorBush.Ego.NefsEdit.Commands;
using VictorBush.Ego.NefsEdit.Services;
using VictorBush.Ego.NefsEdit.Workspace;
using VictorBush.Ego.NefsLib.ArchiveSource;
using VictorBush.Ego.NefsLib.Item;
using WeifenLuo.WinFormsUI.Docking;

namespace VictorBush.Ego.NefsEdit.UI;

/// <summary>
/// Main application form.
/// </summary>
internal partial class EditorForm : Form
{
	private static readonly string DockLayoutFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dockpanel.xml");

	private readonly ILogger<EditorForm> logger;
	private readonly IProgressService progressService;
	private ArchiveDebugForm archiveDebugForm;
	private BrowseAllForm browseAllForm;
	private BrowseTreeForm browseTreeForm;
	private ConsoleForm consoleForm;
	private ItemDebugForm itemDebugForm;
	private ItemPreviewForm itemPreviewForm;
	private PropertyGridForm selectedFilePropertyForm;

	/// <summary>
	/// Initializes a new instance of the <see cref="EditorForm"/> class.
	/// </summary>
	public EditorForm(
		ILogger<EditorForm> logger,
		INefsEditWorkspace workspace,
		IUiService uiService,
		ISettingsService settingsService,
		IProgressService progressService)
	{
		InitializeComponent();
		UiService = uiService ?? throw new ArgumentNullException(nameof(uiService));
		SettingsService = settingsService ?? throw new ArgumentNullException(nameof(settingsService));
		this.progressService = progressService ?? throw new ArgumentNullException(nameof(progressService));
		this.logger = logger ?? throw new ArgumentNullException(nameof(logger));
		Workspace = workspace ?? throw new ArgumentNullException(nameof(workspace));
		Workspace.ArchiveOpened += OnWorkspaceArchiveOpened;
		Workspace.ArchiveClosed += OnWorkspaceArchiveClosed;
		Workspace.ArchiveSaved += OnWorkspaceArchiveSaved;
		Workspace.CommandExecuted += OnWorkspaceCommandExecuted;
		Workspace.SelectedItemsChanged += OnWorkspaceSelectedItemsChanged;
	}

	private ISettingsService SettingsService { get; }

	private IUiService UiService { get; }

	/// <summary>
	/// Gets the workspace.
	/// </summary>
	private INefsEditWorkspace Workspace { get; }

	/// <summary>
	/// Opens the item context menu if there is an item selected.
	/// </summary>
	/// <param name="position">Where to open the menu at.</param>
	public void ShowItemContextMenu(Point position)
	{
		if (Workspace.SelectedItems.Count == 0)
		{
			return;
		}

		/* Show the context menu */
		this.itemContextMenuStrip.Show(position);
	}

	private void AboutToolStripMenuItem_Click(object sender, EventArgs e)
	{
		UiService.ShowMessageBox($"Version {Application.ProductVersion}", title: "About");
	}

	private void ArchiveDebugMainMenuItem_Click(Object sender, EventArgs e)
	{
		this.archiveDebugForm.Show();
		this.archiveDebugForm.Focus();
	}

	private async void CloseMainMenuItem_Click(Object sender, EventArgs e)
	{
		await Workspace.CloseArchiveAsync();
	}

	private void ConsoleToolStripMenuItem_Click(object sender, EventArgs e)
	{
		this.consoleForm.Show();
		this.consoleForm.Focus();
	}

	private void DebugViewToolStripMenuItem_Click(object sender, EventArgs e)
	{
		this.browseAllForm.Show();
		this.browseAllForm.Focus();
	}

	private void EditorForm_FormClosing(object sender, FormClosingEventArgs e)
	{
		Quit(e);
		if (!e.Cancel)
		{
			SaveWindowAndLayout();
		}
	}

	private void EditorForm_Load(object sender, EventArgs e)
	{
		// Set the dockpanel theme
		var theme = new VS2015LightTheme();
		this.browserDockPanel.Theme = theme;

		// Create the different forms for the editor
		this.browseAllForm = new BrowseAllForm(Workspace, this, UiService);
		this.browseTreeForm = new BrowseTreeForm(Workspace, this, UiService);
		this.selectedFilePropertyForm = new PropertyGridForm();
		this.consoleForm = new ConsoleForm();
		this.archiveDebugForm = new ArchiveDebugForm(Workspace, UiService);
		this.itemDebugForm = new ItemDebugForm(Workspace, UiService);
		this.itemPreviewForm = new ItemPreviewForm(Workspace, UiService);

		// Redirect standard output to our console form
		this.consoleForm.SetupConsole();

		// Load settings and restore window bounds
		SettingsService.Load();
		RestoreWindowBounds();

		// Restore dock layout if saved, otherwise reset to default
		LoadDockLayoutOrDefault();

		// Setup menu item initial state
		UpdateMenuItems();

		Shown += EditorForm_FirstShown;
	}

	private async void EditorForm_FirstShown(object? sender, EventArgs e)
	{
		// Unsubscribe so it only runs once
		Shown -= EditorForm_FirstShown;

		// Handle Args
		await Workspace.HandleCliArgs();
	}

	private void ExitToolStripMenuItem_Click(object sender, EventArgs e)
	{
		// Quit the application
		Application.Exit();
	}

	private async void extractRawToToolStripMenuItem_Click(object sender, EventArgs e)
	{
		await Workspace.ExtractItemsRawByDialogAsync(Workspace.SelectedItems);
	}

	private void CopyPathToolStripMenuItem_Click(object? sender, EventArgs e)
	{
		if (Workspace.Archive == null || Workspace.SelectedItems.Count == 0)
		{
			return;
		}

		var paths = Workspace.SelectedItems
			.Select(i => Workspace.Archive.Items.GetItemFilePath(i.Id).Replace('\\', '/'))
			.ToArray();
		if (paths.Length > 0)
		{
			Clipboard.SetText(string.Join(Environment.NewLine, paths));
		}
	}

	private async void ExportPatchMainMenuItem_Click(object? sender, EventArgs e)
	{
		await Workspace.ExportHeadlessPatchByDialogAsync();
	}

	private async void ExportModPackageMainMenuItem_Click(object? sender, EventArgs e)
	{
		await Workspace.ExportModPackageByDialogAsync();
	}

	private void FindInArchiveMainMenuItem_Click(object? sender, EventArgs e)
	{
		this.browseTreeForm.Show();
		this.browseTreeForm.Focus();
		this.browseTreeForm.FocusSearch();
	}

	private void ResetLayoutMainMenuItem_Click(object? sender, EventArgs e)
	{
		if (File.Exists(DockLayoutFilePath))
		{
			try
			{
				File.Delete(DockLayoutFilePath);
			}
			catch
			{
				// Ignore cleanup errors
			}
		}

		ResetToDefaultLayout();
	}

	private async void ExtractToContextMenuItem_Click(object sender, EventArgs e)
	{
		await Workspace.ExtractItemsByDialogAsync(Workspace.SelectedItems);
	}

	private async void ExtractToToolStripMenuItem_Click(object sender, EventArgs e)
	{
		await Workspace.ExtractItemsByDialogAsync(Workspace.SelectedItems);
	}

	private void ItemDebugViewMainMenuItem_Click(object sender, EventArgs e)
	{
		this.itemDebugForm.Show();
		this.itemDebugForm.Focus();
	}

	private void FilePreviewMainMenuItem_Click(object sender, EventArgs e)
	{
		this.itemPreviewForm.Show();
		this.itemPreviewForm.Focus();
	}

	private void ItemDetailsToolStripMenuItem_Click(object sender, EventArgs e)
	{
		this.selectedFilePropertyForm.Show();
		this.selectedFilePropertyForm.Focus();
	}

	private void OnWorkspaceArchiveClosed(object? sender, EventArgs e)
	{
		UiService.Dispatcher.Invoke(() =>
		{
			UpdateTitle();
			UpdateMenuItems();
		});
	}

	private void OnWorkspaceArchiveOpened(object? sender, EventArgs e)
	{
		// Update - must do on UI thread
		UiService.Dispatcher.Invoke(() =>
		{
			UpdateTitle();
			UpdateMenuItems();
		});
	}

	private void OnWorkspaceArchiveSaved(object? sender, EventArgs e)
	{
		UiService.Dispatcher.Invoke(() =>
		{
			UpdateTitle();
			UpdateMenuItems();
		});
	}

	private void OnWorkspaceCommandExecuted(object? sender, NefsEditCommandEventArgs e)
	{
		UpdateTitle();
		UpdateMenuItems();
		this.selectedFilePropertyForm.RefreshGrid();
	}

	private void OnWorkspaceSelectedItemsChanged(object? sender, EventArgs e)
	{
		var items = Workspace.SelectedItems;

		// Set which item shows up in the Item's property window
		if (items.Count == 1)
		{
			this.selectedFilePropertyForm.SetSelectedObject(items[0]);
		}
		else
		{
			this.selectedFilePropertyForm.SetSelectedObject(null);
		}

		// Set "Item" menu visibility
		UpdateMenuItems();

		if (items.Count == 0)
		{
			return;
		}

		// Set visibility of the Replace menu option
		if (items.Count > 1 || items[0].Type == NefsItemType.Directory)
		{
			// Can't replace directories or multiple files right now
			this.ReplaceContextMenuItem.Visible = false;
			this.replaceMainMenuItem.Enabled = false;
		}
		else
		{
			// Single file selected, can replace
			this.ReplaceContextMenuItem.Visible = true;
			this.replaceMainMenuItem.Enabled = true;
		}
	}

	private async void OpenToolStripMenuItem_Click(object sender, EventArgs e)
	{
		await Workspace.OpenArchiveByDialogAsync();
	}

	private void OptionsMainMenuItem_Click(object sender, EventArgs e)
	{
		UiService.ShowSettingsDialog(SettingsService);
	}

	private async void QuickExtractContextMenuItem_Click(object sender, EventArgs e)
	{
		await Workspace.ExtractItemsByQuickExtractAsync(Workspace.SelectedItems);
	}

	private async void QuickExtractToolStripMenuItem_Click(object sender, EventArgs e)
	{
		await Workspace.ExtractItemsByQuickExtractAsync(Workspace.SelectedItems);
	}

	private async void Quit(FormClosingEventArgs e)
	{
		if (Workspace.Archive is null || !Workspace.ArchiveIsModified)
		{
			return;
		}

		// Archive has been modified; prompt to save before exit
		var result = UiService.ShowMessageBox(
			$"Save archive {Workspace.ArchiveSource!.FilePath}?", "Save?", MessageBoxButtons.YesNoCancel);

		if (result == DialogResult.Yes)
		{
			// Cancel exiting the application - we need to wait for the save to finish
			if (e != null)
			{
				e.Cancel = true;
			}

			/* Trigger the save */
			var saved = await Workspace.SaveArchiveAsync();
			if (saved)
			{
				/* Saved successfully, quit now */
				Application.Exit();
			}
		}
		else if (result == DialogResult.Cancel)
		{
			if (e != null)
			{
				e.Cancel = true;
			}
		}
	}

	private void RedoMainMenuItem_Click(object sender, EventArgs e)
	{
		Workspace.Redo();
	}

	private void ReplaceToolStripMenuItem_Click(object sender, EventArgs e)
	{
		Workspace.ReplaceSeletedItemByDialog();
	}

	private void ConfigureDockDefaults()
	{
		this.browseTreeForm.CloseButton = false;
		this.browseTreeForm.CloseButtonVisible = false;
		this.browseTreeForm.DockAreas = DockAreas.Document | DockAreas.Float;
		this.browseTreeForm.HideOnClose = true;

		this.browseAllForm.CloseButton = false;
		this.browseAllForm.CloseButtonVisible = false;
		this.browseAllForm.DockAreas = DockAreas.Document | DockAreas.Float;
		this.browseAllForm.HideOnClose = true;

		this.archiveDebugForm.CloseButton = false;
		this.archiveDebugForm.CloseButtonVisible = false;
		this.archiveDebugForm.DockAreas = DockAreas.Document | DockAreas.Float;
		this.archiveDebugForm.HideOnClose = true;

		this.itemDebugForm.CloseButton = false;
		this.itemDebugForm.CloseButtonVisible = false;
		this.itemDebugForm.DockAreas = DockAreas.Document | DockAreas.Float;
		this.itemDebugForm.HideOnClose = true;

		this.itemPreviewForm.Text = "File Preview";
		this.itemPreviewForm.DockAreas = DockAreas.Document | DockAreas.DockLeft | DockAreas.DockRight | DockAreas.DockTop | DockAreas.DockBottom | DockAreas.Float;
		this.itemPreviewForm.HideOnClose = true;

		this.selectedFilePropertyForm.Text = "Item Details";
		this.selectedFilePropertyForm.HideOnClose = true;

		this.consoleForm.Text = "Console";
		this.consoleForm.HideOnClose = true;
	}

	private IDockContent? DeserializeDockContent(string persistString)
	{
		if (persistString == typeof(BrowseTreeForm).FullName) return this.browseTreeForm;
		if (persistString == typeof(BrowseAllForm).FullName) return this.browseAllForm;
		if (persistString == typeof(ArchiveDebugForm).FullName) return this.archiveDebugForm;
		if (persistString == typeof(ItemDebugForm).FullName) return this.itemDebugForm;
		if (persistString == typeof(ItemPreviewForm).FullName) return this.itemPreviewForm;
		if (persistString == typeof(PropertyGridForm).FullName) return this.selectedFilePropertyForm;
		if (persistString == typeof(ConsoleForm).FullName) return this.consoleForm;
		return null;
	}

	private void LoadDockLayoutOrDefault()
	{
		ConfigureDockDefaults();

		if (File.Exists(DockLayoutFilePath))
		{
			try
			{
				this.browserDockPanel.LoadFromXml(DockLayoutFilePath, DeserializeDockContent);
				if (this.itemPreviewForm.DockPanel == null && this.browseTreeForm.Pane != null)
				{
					this.itemPreviewForm.Show(this.browseTreeForm.Pane, DockAlignment.Bottom, 0.45);
				}

				return;
			}
			catch (Exception ex)
			{
				this.logger.LogWarning(ex, "Failed to load saved dock layout; falling back to default.");
			}
		}

		ResetToDefaultLayout();
	}

	private void RestoreWindowBounds()
	{
		if (SettingsService.WindowLeft is int left &&
			SettingsService.WindowTop is int top &&
			SettingsService.WindowWidth is int width &&
			SettingsService.WindowHeight is int height &&
			width >= 400 &&
			height >= 300)
		{
			var bounds = new Rectangle(left, top, width, height);
			var visibleOnScreen = Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(bounds));
			if (visibleOnScreen)
			{
				StartPosition = FormStartPosition.Manual;
				Bounds = bounds;
			}
		}

		if (SettingsService.WindowMaximized)
		{
			WindowState = FormWindowState.Maximized;
		}
	}

	private void SaveWindowAndLayout()
	{
		try
		{
			var isMaximized = WindowState == FormWindowState.Maximized;
			var bounds = isMaximized ? RestoreBounds : Bounds;
			SettingsService.WindowLeft = bounds.Left;
			SettingsService.WindowTop = bounds.Top;
			SettingsService.WindowWidth = bounds.Width;
			SettingsService.WindowHeight = bounds.Height;
			SettingsService.WindowMaximized = isMaximized;
			SettingsService.Save();
		}
		catch (Exception ex)
		{
			this.logger.LogWarning(ex, "Failed to save window settings.");
		}

		try
		{
			this.browserDockPanel.SaveAsXml(DockLayoutFilePath, Encoding.UTF8);
		}
		catch (Exception ex)
		{
			this.logger.LogWarning(ex, "Failed to save dock layout.");
		}
	}

	/// <summary>
	/// Resets the editor form to the default layout with the default windows open and docked in their default locations.
	/// </summary>
	private void ResetToDefaultLayout()
	{
		this.browserDockPanel.SuspendLayout(true);
		try
		{
			foreach (var content in new DockContent[]
			{
				this.browseTreeForm,
				this.browseAllForm,
				this.archiveDebugForm,
				this.itemDebugForm,
				this.itemPreviewForm,
				this.selectedFilePropertyForm,
				this.consoleForm,
			})
			{
				content.DockPanel = null;
			}

			ConfigureDockDefaults();

			this.browseTreeForm.Show(this.browserDockPanel, DockState.Document);
			this.browseAllForm.Show(this.browserDockPanel, DockState.Document);
			this.archiveDebugForm.Show(this.browserDockPanel, DockState.Document);
			this.itemDebugForm.Show(this.browserDockPanel, DockState.Document);
			this.browseTreeForm.Activate();

			this.itemPreviewForm.Show(this.browseTreeForm.Pane, DockAlignment.Bottom, 0.45);
			this.selectedFilePropertyForm.Show(this.browserDockPanel, DockState.DockRight);
			this.consoleForm.Show(this.browserDockPanel, DockState.DockBottom);
		}
		finally
		{
			this.browserDockPanel.ResumeLayout(true, true);
		}
	}

	private async void SaveAsToolStripMenuItem_Click(object sender, EventArgs e)
	{
		await Workspace.SaveArchiveByDialogAsync();
	}

	private async void SaveToolStripMenuItem_Click(object sender, EventArgs e)
	{
		await Workspace.SaveArchiveAsync();
	}

	private void SetExtractionDirectoryToolStripMenuItem_Click(object sender, EventArgs e)
	{
		SettingsService.ChooseQuickExtractDir();
	}

	private void TreeViewToolStripMenuItem_Click(object sender, EventArgs e)
	{
		this.browseTreeForm.Show();
		this.browseTreeForm.Focus();
	}

	private void UndoMainMenuItem_Click(object sender, EventArgs e)
	{
		Workspace.Undo();
	}

	private void UpdateMenuItems()
	{
		this.itemMainMenuItem.Visible = Workspace.SelectedItems.Count > 0;
		this.undoMainMenuItem.Enabled = Workspace.CanUndo;
		this.redoMainMenuItem.Enabled = Workspace.CanRedo;
		this.findInArchiveMainMenuItem.Enabled = Workspace.Archive != null;
		this.saveAsMainMenuItem.Enabled = Workspace.Archive != null;
		this.saveMainMenuItem.Enabled = Workspace.ArchiveIsModified;
		this.exportPatchMainMenuItem.Enabled = Workspace.ArchiveSource is HeadlessSource && Workspace.ArchiveIsModified;
		this.exportModPackageMainMenuItem.Enabled = Workspace.ArchiveSource is HeadlessSource && Workspace.ArchiveIsModified;
		this.closeMainMenuItem.Enabled = Workspace.Archive != null;
	}

	private void UpdateTitle()
	{
		var archive = Workspace.Archive;
		var archivePath = archive != null ? Workspace.ArchiveSource!.FilePath : "";
		var modifiedStar = Workspace.ArchiveIsModified ? "*" : "";
		var separator = archive != null ? " - " : "";

		Text = $"{archivePath}{modifiedStar}{separator}NeFS Edit";
	}
}
