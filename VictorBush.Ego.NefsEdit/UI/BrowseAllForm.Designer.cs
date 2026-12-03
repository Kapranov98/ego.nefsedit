namespace VictorBush.Ego.NefsEdit.UI
{
    partial class BrowseAllForm
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.itemsListView = new System.Windows.Forms.ListView();
            this.filterPanel = new System.Windows.Forms.Panel();
            this.filterTextBox = new System.Windows.Forms.TextBox();
            this.filterClearButton = new System.Windows.Forms.Button();
            this.filterCountLabel = new System.Windows.Forms.Label();
            this.filterPanel.SuspendLayout();
            this.SuspendLayout();
            // 
            // filterPanel
            // 
            this.filterPanel.Controls.Add(this.filterCountLabel);
            this.filterPanel.Controls.Add(this.filterClearButton);
            this.filterPanel.Controls.Add(this.filterTextBox);
            this.filterPanel.Dock = System.Windows.Forms.DockStyle.Top;
            this.filterPanel.Location = new System.Drawing.Point(0, 0);
            this.filterPanel.Name = "filterPanel";
            this.filterPanel.Padding = new System.Windows.Forms.Padding(4);
            this.filterPanel.Size = new System.Drawing.Size(609, 31);
            this.filterPanel.TabIndex = 0;
            // 
            // filterTextBox
            // 
            this.filterTextBox.Location = new System.Drawing.Point(4, 4);
            this.filterTextBox.Name = "filterTextBox";
            this.filterTextBox.PlaceholderText = "Filter by filename or path...";
            this.filterTextBox.Size = new System.Drawing.Size(260, 23);
            this.filterTextBox.TabIndex = 0;
            this.filterTextBox.TextChanged += new System.EventHandler(this.FilterTextBox_TextChanged);
            // 
            // filterClearButton
            // 
            this.filterClearButton.Location = new System.Drawing.Point(270, 3);
            this.filterClearButton.Name = "filterClearButton";
            this.filterClearButton.Size = new System.Drawing.Size(52, 25);
            this.filterClearButton.TabIndex = 1;
            this.filterClearButton.Text = "Clear";
            this.filterClearButton.UseVisualStyleBackColor = true;
            this.filterClearButton.Click += new System.EventHandler(this.FilterClearButton_Click);
            // 
            // filterCountLabel
            // 
            this.filterCountLabel.AutoSize = true;
            this.filterCountLabel.Location = new System.Drawing.Point(330, 8);
            this.filterCountLabel.Name = "filterCountLabel";
            this.filterCountLabel.Size = new System.Drawing.Size(0, 15);
            this.filterCountLabel.TabIndex = 2;
            // 
            // itemsListView
            // 
            this.itemsListView.Dock = System.Windows.Forms.DockStyle.Fill;
            this.itemsListView.FullRowSelect = true;
            this.itemsListView.GridLines = true;
            this.itemsListView.Location = new System.Drawing.Point(0, 31);
            this.itemsListView.Margin = new System.Windows.Forms.Padding(2);
            this.itemsListView.Name = "itemsListView";
            this.itemsListView.Size = new System.Drawing.Size(609, 468);
            this.itemsListView.TabIndex = 1;
            this.itemsListView.UseCompatibleStateImageBehavior = false;
            this.itemsListView.View = System.Windows.Forms.View.Details;
            this.itemsListView.SelectedIndexChanged += new System.EventHandler(this.ItemsListView_SelectedIndexChanged);
            this.itemsListView.MouseUp += new System.Windows.Forms.MouseEventHandler(this.ItemsListView_MouseUp);
            // 
            // BrowseAllForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(609, 499);
            this.Controls.Add(this.itemsListView);
            this.Controls.Add(this.filterPanel);
            this.Margin = new System.Windows.Forms.Padding(2);
            this.Name = "BrowseAllForm";
            this.Text = "Debug View";
            this.filterPanel.ResumeLayout(false);
            this.filterPanel.PerformLayout();
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.ListView itemsListView;
        private System.Windows.Forms.Panel filterPanel;
        private System.Windows.Forms.TextBox filterTextBox;
        private System.Windows.Forms.Button filterClearButton;
        private System.Windows.Forms.Label filterCountLabel;
    }
}
