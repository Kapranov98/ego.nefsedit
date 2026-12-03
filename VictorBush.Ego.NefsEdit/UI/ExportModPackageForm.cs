// See LICENSE.txt for license information.

using System.IO;
using VictorBush.Ego.NefsEdit.Utility;

namespace VictorBush.Ego.NefsEdit.UI;

/// <summary>
/// Dialog for configuring a redistributable mod package export.
/// </summary>
internal sealed class ExportModPackageForm : Form
{
	private readonly string? sourceSku;
	private readonly TextBox packageNameBox;
	private readonly TextBox outputDirBox;
	private readonly CheckBox externalLngCheckBox;
	private readonly TextBox targetSkuBox;
	private readonly CheckBox aliasEngJapCheckBox;

	public ExportModPackageForm(string? sourceSku, int replacedLngCount)
	{
		this.sourceSku = sourceSku;

		Text = "Export Mod Package";
		FormBorderStyle = FormBorderStyle.FixedDialog;
		MaximizeBox = false;
		MinimizeBox = false;
		StartPosition = FormStartPosition.CenterParent;
		ClientSize = new Size(500, 265);
		Font = new Font("Segoe UI", 9F);

		var nameLabel = new Label { Text = "Package Name:", Location = new Point(14, 14), AutoSize = true };
		this.packageNameBox = new TextBox
		{
			Text = "F1 25 Mod Patch",
			Location = new Point(14, 34),
			Width = 470,
		};

		var outLabel = new Label { Text = "Output Folder:", Location = new Point(14, 66), AutoSize = true };
		this.outputDirBox = new TextBox { Location = new Point(14, 86), Width = 382 };
		var browseBtn = new Button { Text = "Browse...", Location = new Point(402, 84), Width = 82, Height = 26 };
		browseBtn.Click += OnBrowseClick;

		var hasLngAndSku = replacedLngCount > 0 && !string.IsNullOrEmpty(sourceSku);
		this.externalLngCheckBox = new CheckBox
		{
			Text = "Put .lng in external folder via system/config_sku.xml (any file size)",
			Location = new Point(14, 122),
			Width = 470,
			Checked = hasLngAndSku,
			Enabled = hasLngAndSku,
		};
		this.externalLngCheckBox.CheckedChanged += (_, _) => UpdateSkuControls();

		var skuLenText = hasLngAndSku ? $" (current: '{sourceSku}', {sourceSku!.Length} chars)" : "";
		var skuLabel = new Label { Text = $"External SKU folder name{skuLenText}:", Location = new Point(32, 150), AutoSize = true };
		this.targetSkuBox = new TextBox
		{
			Location = new Point(32, 170),
			Width = 220,
			Text = hasLngAndSku ? ModPackageExporter.BuildDefaultTargetSku(sourceSku!) : "",
			Enabled = hasLngAndSku,
		};

		this.aliasEngJapCheckBox = new CheckBox
		{
			Text = "Alias to language_eng.lng + language_jap.lng",
			Location = new Point(260, 172),
			Width = 226,
			Checked = hasLngAndSku && replacedLngCount == 1,
			Enabled = hasLngAndSku,
		};

		var okBtn = new Button { Text = "Export", Location = new Point(316, 222), Width = 80, Height = 28 };
		okBtn.Click += OnOkClick;
		var cancelBtn = new Button { Text = "Cancel", Location = new Point(404, 222), Width = 80, Height = 28, DialogResult = DialogResult.Cancel };

		AcceptButton = okBtn;
		CancelButton = cancelBtn;

		Controls.Add(nameLabel);
		Controls.Add(this.packageNameBox);
		Controls.Add(outLabel);
		Controls.Add(this.outputDirBox);
		Controls.Add(browseBtn);
		Controls.Add(this.externalLngCheckBox);
		Controls.Add(skuLabel);
		Controls.Add(this.targetSkuBox);
		Controls.Add(this.aliasEngJapCheckBox);
		Controls.Add(okBtn);
		Controls.Add(cancelBtn);
	}

	public string PackageName => this.packageNameBox.Text.Trim();

	public string OutputDirectory => this.outputDirBox.Text.Trim();

	public bool RedirectLngExternal => this.externalLngCheckBox.Checked;

	public string TargetSku => this.targetSkuBox.Text.Trim();

	public bool AliasEngAndJap => this.aliasEngJapCheckBox.Checked;

	private void UpdateSkuControls()
	{
		var on = this.externalLngCheckBox.Checked;
		this.targetSkuBox.Enabled = on;
		this.aliasEngJapCheckBox.Enabled = on;
	}

	private void OnBrowseClick(object? sender, EventArgs e)
	{
		using var dlg = new FolderBrowserDialog { Description = "Choose output folder for the mod package" };
		if (Directory.Exists(this.outputDirBox.Text))
		{
			dlg.SelectedPath = this.outputDirBox.Text;
		}

		if (dlg.ShowDialog(this) == DialogResult.OK)
		{
			this.outputDirBox.Text = dlg.SelectedPath;
		}
	}

	private void OnOkClick(object? sender, EventArgs e)
	{
		if (string.IsNullOrWhiteSpace(PackageName))
		{
			MessageBox.Show(this, "Please enter a package name.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
			return;
		}

		if (string.IsNullOrWhiteSpace(OutputDirectory))
		{
			MessageBox.Show(this, "Please choose an output folder.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
			return;
		}

		if (RedirectLngExternal && !string.IsNullOrEmpty(this.sourceSku))
		{
			if (TargetSku.Length != this.sourceSku.Length)
			{
				MessageBox.Show(
					this,
					$"Target SKU folder name must be exactly {this.sourceSku.Length} characters (same as '{this.sourceSku}').",
					Text,
					MessageBoxButtons.OK,
					MessageBoxIcon.Warning);
				return;
			}
		}

		DialogResult = DialogResult.OK;
		Close();
	}
}
