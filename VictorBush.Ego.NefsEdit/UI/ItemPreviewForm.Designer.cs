#nullable enable
namespace VictorBush.Ego.NefsEdit.UI
{
    partial class ItemPreviewForm
    {
        private System.ComponentModel.IContainer? components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                this.loadCts?.Cancel();
                this.loadCts?.Dispose();
                components?.Dispose();
            }
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            this.topPanel = new System.Windows.Forms.Panel();
            this.statusLabel = new System.Windows.Forms.Label();
            this.modeComboBox = new System.Windows.Forms.ComboBox();
            this.searchTextBox = new System.Windows.Forms.TextBox();
            this.findNextButton = new System.Windows.Forms.Button();
            this.wordWrapCheckBox = new System.Windows.Forms.CheckBox();
            this.prettyXmlCheckBox = new System.Windows.Forms.CheckBox();
            this.exportLngButton = new System.Windows.Forms.Button();
            this.loadFullButton = new System.Windows.Forms.Button();
            this.textBox = new System.Windows.Forms.TextBox();
            this.lngListView = new System.Windows.Forms.ListView();
            this.colIndex = new System.Windows.Forms.ColumnHeader();
            this.colKey = new System.Windows.Forms.ColumnHeader();
            this.colValue = new System.Windows.Forms.ColumnHeader();
            this.topPanel.SuspendLayout();
            this.SuspendLayout();
            //
            // topPanel
            //
            this.topPanel.Controls.Add(this.loadFullButton);
            this.topPanel.Controls.Add(this.exportLngButton);
            this.topPanel.Controls.Add(this.prettyXmlCheckBox);
            this.topPanel.Controls.Add(this.wordWrapCheckBox);
            this.topPanel.Controls.Add(this.findNextButton);
            this.topPanel.Controls.Add(this.searchTextBox);
            this.topPanel.Controls.Add(this.modeComboBox);
            this.topPanel.Controls.Add(this.statusLabel);
            this.topPanel.Dock = System.Windows.Forms.DockStyle.Top;
            this.topPanel.Location = new System.Drawing.Point(0, 0);
            this.topPanel.Name = "topPanel";
            this.topPanel.Padding = new System.Windows.Forms.Padding(4);
            this.topPanel.Size = new System.Drawing.Size(740, 58);
            this.topPanel.TabIndex = 0;
            //
            // statusLabel
            //
            this.statusLabel.AutoEllipsis = true;
            this.statusLabel.Dock = System.Windows.Forms.DockStyle.Top;
            this.statusLabel.Location = new System.Drawing.Point(4, 4);
            this.statusLabel.Name = "statusLabel";
            this.statusLabel.Size = new System.Drawing.Size(732, 20);
            this.statusLabel.TabIndex = 0;
            this.statusLabel.Text = "Select a file to preview.";
            //
            // modeComboBox
            //
            this.modeComboBox.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            this.modeComboBox.FormattingEnabled = true;
            this.modeComboBox.Items.AddRange(new object[] { "Auto", "Text", "Hex", "LNG", "ERPK" });
            this.modeComboBox.Location = new System.Drawing.Point(4, 27);
            this.modeComboBox.Name = "modeComboBox";
            this.modeComboBox.Size = new System.Drawing.Size(80, 23);
            this.modeComboBox.TabIndex = 1;
            this.modeComboBox.SelectedIndexChanged += new System.EventHandler(this.ModeComboBox_SelectedIndexChanged);
            //
            // searchTextBox
            //
            this.searchTextBox.Location = new System.Drawing.Point(90, 27);
            this.searchTextBox.Name = "searchTextBox";
            this.searchTextBox.PlaceholderText = "Search...";
            this.searchTextBox.Size = new System.Drawing.Size(200, 23);
            this.searchTextBox.TabIndex = 2;
            this.searchTextBox.TextChanged += new System.EventHandler(this.SearchTextBox_TextChanged);
            this.searchTextBox.KeyDown += new System.Windows.Forms.KeyEventHandler(this.SearchTextBox_KeyDown);
            //
            // findNextButton
            //
            this.findNextButton.Location = new System.Drawing.Point(296, 26);
            this.findNextButton.Name = "findNextButton";
            this.findNextButton.Size = new System.Drawing.Size(58, 25);
            this.findNextButton.TabIndex = 3;
            this.findNextButton.Text = "Find";
            this.findNextButton.UseVisualStyleBackColor = true;
            this.findNextButton.Click += new System.EventHandler(this.FindNextButton_Click);
            //
            // wordWrapCheckBox
            //
            this.wordWrapCheckBox.AutoSize = true;
            this.wordWrapCheckBox.Location = new System.Drawing.Point(362, 29);
            this.wordWrapCheckBox.Name = "wordWrapCheckBox";
            this.wordWrapCheckBox.Size = new System.Drawing.Size(56, 19);
            this.wordWrapCheckBox.TabIndex = 4;
            this.wordWrapCheckBox.Text = "Wrap";
            this.wordWrapCheckBox.UseVisualStyleBackColor = true;
            this.wordWrapCheckBox.CheckedChanged += new System.EventHandler(this.WordWrapCheckBox_CheckedChanged);
            //
            // prettyXmlCheckBox
            //
            this.prettyXmlCheckBox.AutoSize = true;
            this.prettyXmlCheckBox.Checked = true;
            this.prettyXmlCheckBox.CheckState = System.Windows.Forms.CheckState.Checked;
            this.prettyXmlCheckBox.Location = new System.Drawing.Point(424, 29);
            this.prettyXmlCheckBox.Name = "prettyXmlCheckBox";
            this.prettyXmlCheckBox.Size = new System.Drawing.Size(80, 19);
            this.prettyXmlCheckBox.TabIndex = 5;
            this.prettyXmlCheckBox.Text = "Format XML";
            this.prettyXmlCheckBox.UseVisualStyleBackColor = true;
            this.prettyXmlCheckBox.CheckedChanged += new System.EventHandler(this.PrettyXmlCheckBox_CheckedChanged);
            //
            // exportLngButton
            //
            this.exportLngButton.Location = new System.Drawing.Point(362, 26);
            this.exportLngButton.Name = "exportLngButton";
            this.exportLngButton.Size = new System.Drawing.Size(96, 25);
            this.exportLngButton.TabIndex = 6;
            this.exportLngButton.Text = "Export LNG...";
            this.exportLngButton.UseVisualStyleBackColor = true;
            this.exportLngButton.Visible = false;
            this.exportLngButton.Click += new System.EventHandler(this.ExportLngButton_Click);
            //
            // loadFullButton
            //
            this.loadFullButton.Location = new System.Drawing.Point(512, 26);
            this.loadFullButton.Name = "loadFullButton";
            this.loadFullButton.Size = new System.Drawing.Size(82, 25);
            this.loadFullButton.TabIndex = 7;
            this.loadFullButton.Text = "Load Full";
            this.loadFullButton.UseVisualStyleBackColor = true;
            this.loadFullButton.Visible = false;
            this.loadFullButton.Click += new System.EventHandler(this.LoadFullButton_Click);
            //
            // textBox
            //
            this.textBox.BackColor = System.Drawing.SystemColors.Window;
            this.textBox.Dock = System.Windows.Forms.DockStyle.Fill;
            this.textBox.Font = new System.Drawing.Font("Consolas", 9.75F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point);
            this.textBox.Location = new System.Drawing.Point(0, 58);
            this.textBox.MaxLength = 0;
            this.textBox.Multiline = true;
            this.textBox.Name = "textBox";
            this.textBox.ReadOnly = true;
            this.textBox.ScrollBars = System.Windows.Forms.ScrollBars.Both;
            this.textBox.Size = new System.Drawing.Size(740, 392);
            this.textBox.TabIndex = 1;
            this.textBox.WordWrap = false;
            //
            // lngListView
            //
            this.lngListView.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] {
            this.colIndex,
            this.colKey,
            this.colValue});
            this.lngListView.Dock = System.Windows.Forms.DockStyle.Fill;
            this.lngListView.FullRowSelect = true;
            this.lngListView.GridLines = true;
            this.lngListView.HideSelection = false;
            this.lngListView.Location = new System.Drawing.Point(0, 58);
            this.lngListView.Name = "lngListView";
            this.lngListView.Size = new System.Drawing.Size(740, 392);
            this.lngListView.TabIndex = 2;
            this.lngListView.UseCompatibleStateImageBehavior = false;
            this.lngListView.View = System.Windows.Forms.View.Details;
            this.lngListView.VirtualMode = true;
            this.lngListView.Visible = false;
            this.lngListView.ColumnClick += new System.Windows.Forms.ColumnClickEventHandler(this.LngListView_ColumnClick);
            this.lngListView.RetrieveVirtualItem += new System.Windows.Forms.RetrieveVirtualItemEventHandler(this.LngListView_RetrieveVirtualItem);
            this.lngListView.DoubleClick += new System.EventHandler(this.LngListView_DoubleClick);
            this.lngListView.KeyDown += new System.Windows.Forms.KeyEventHandler(this.LngListView_KeyDown);
            //
            // colIndex
            //
            this.colIndex.Text = "#";
            this.colIndex.Width = 55;
            //
            // colKey
            //
            this.colKey.Text = "Key";
            this.colKey.Width = 240;
            //
            // colValue
            //
            this.colValue.Text = "Text";
            this.colValue.Width = 420;
            //
            // ItemPreviewForm
            //
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(740, 450);
            this.Controls.Add(this.lngListView);
            this.Controls.Add(this.textBox);
            this.Controls.Add(this.topPanel);
            this.Name = "ItemPreviewForm";
            this.Text = "File Preview";
            this.topPanel.ResumeLayout(false);
            this.topPanel.PerformLayout();
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        private System.Windows.Forms.Panel topPanel;
        private System.Windows.Forms.Label statusLabel;
        private System.Windows.Forms.ComboBox modeComboBox;
        private System.Windows.Forms.TextBox searchTextBox;
        private System.Windows.Forms.Button findNextButton;
        private System.Windows.Forms.CheckBox wordWrapCheckBox;
        private System.Windows.Forms.CheckBox prettyXmlCheckBox;
        private System.Windows.Forms.Button exportLngButton;
        private System.Windows.Forms.Button loadFullButton;
        private System.Windows.Forms.TextBox textBox;
        private System.Windows.Forms.ListView lngListView;
        private System.Windows.Forms.ColumnHeader colIndex;
        private System.Windows.Forms.ColumnHeader colKey;
        private System.Windows.Forms.ColumnHeader colValue;
    }
}
