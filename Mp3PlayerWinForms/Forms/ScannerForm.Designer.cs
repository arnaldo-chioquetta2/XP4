namespace XP3.Forms
{
    partial class ScannerForm
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null)) components.Dispose();
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            this.btnSelectFolder = new System.Windows.Forms.Button();
            this.progressBar1 = new System.Windows.Forms.ProgressBar();
            this.txtLog = new System.Windows.Forms.TextBox();
            this.label1 = new System.Windows.Forms.Label();
            this.lblPais = new System.Windows.Forms.Label();
            this.cmbPais = new System.Windows.Forms.ComboBox();
            this.btnNovoPais = new System.Windows.Forms.Button();
            this.chkPaisDesconhecido = new System.Windows.Forms.CheckBox();
            this.btnOkClose = new System.Windows.Forms.Button();
            this.SuspendLayout();
            // 
            // btnSelectFolder
            // 
            this.btnSelectFolder.Location = new System.Drawing.Point(12, 12);
            this.btnSelectFolder.Name = "btnSelectFolder";
            this.btnSelectFolder.Size = new System.Drawing.Size(150, 30);
            this.btnSelectFolder.TabIndex = 0;
            this.btnSelectFolder.Text = "Selecionar Pasta";
            this.btnSelectFolder.UseVisualStyleBackColor = true;
            this.btnSelectFolder.Click += new System.EventHandler(this.btnSelectFolder_Click);
            // 
            // lblPais
            // 
            this.lblPais.AutoSize = true;
            this.lblPais.Location = new System.Drawing.Point(12, 85);
            this.lblPais.Name = "lblPais";
            this.lblPais.Size = new System.Drawing.Size(75, 13);
            this.lblPais.TabIndex = 4;
            this.lblPais.Text = "País da banda";
            // 
            // cmbPais
            // 
            this.cmbPais.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left) 
            | System.Windows.Forms.AnchorStyles.Right)));
            this.cmbPais.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDown;
            this.cmbPais.FormattingEnabled = true;
            this.cmbPais.Location = new System.Drawing.Point(93, 82);
            this.cmbPais.Name = "cmbPais";
            this.cmbPais.Size = new System.Drawing.Size(408, 21);
            this.cmbPais.TabIndex = 5;
            //
            // btnNovoPais
            //
            this.btnNovoPais.Anchor = ((System.Windows.Forms.AnchorStyles)((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Right)));
            this.btnNovoPais.Location = new System.Drawing.Point(507, 82);
            this.btnNovoPais.Name = "btnNovoPais";
            this.btnNovoPais.Size = new System.Drawing.Size(65, 21);
            this.btnNovoPais.TabIndex = 6;
            this.btnNovoPais.Text = "+ País";
            this.btnNovoPais.UseVisualStyleBackColor = true;
            this.btnNovoPais.Click += new System.EventHandler(this.btnNovoPais_Click);
            //
            // chkPaisDesconhecido
            //
            this.chkPaisDesconhecido.AutoSize = true;
            this.chkPaisDesconhecido.Checked = false;
            this.chkPaisDesconhecido.Location = new System.Drawing.Point(93, 109);
            this.chkPaisDesconhecido.Name = "chkPaisDesconhecido";
            this.chkPaisDesconhecido.Size = new System.Drawing.Size(105, 17);
            this.chkPaisDesconhecido.TabIndex = 7;
            this.chkPaisDesconhecido.Text = "N\u00e3o sei o pa\u00eds";
            this.chkPaisDesconhecido.UseVisualStyleBackColor = true;
            this.chkPaisDesconhecido.CheckedChanged += new System.EventHandler(this.chkPaisDesconhecido_CheckedChanged);
            //
            //
            // progressBar1
            // 
            this.progressBar1.Anchor = ((System.Windows.Forms.AnchorStyles)(((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Left) 
            | System.Windows.Forms.AnchorStyles.Right)));
            this.progressBar1.Location = new System.Drawing.Point(12, 136);
            this.progressBar1.Name = "progressBar1";
            this.progressBar1.Size = new System.Drawing.Size(560, 23);
            this.progressBar1.TabIndex = 1;
            // 
            // txtLog
            // 
            this.txtLog.Anchor = ((System.Windows.Forms.AnchorStyles)((((System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom) 
            | System.Windows.Forms.AnchorStyles.Left) 
            | System.Windows.Forms.AnchorStyles.Right)));
            this.txtLog.BackColor = System.Drawing.Color.Black;
            this.txtLog.ForeColor = System.Drawing.Color.Lime;
            this.txtLog.Location = new System.Drawing.Point(12, 165);
            this.txtLog.Multiline = true;
            this.txtLog.Name = "txtLog";
            this.txtLog.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.txtLog.Size = new System.Drawing.Size(560, 211);
            this.txtLog.TabIndex = 2;
            // 
            // label1
            // 
            this.label1.AutoSize = true;
            this.label1.Location = new System.Drawing.Point(170, 21);
            this.label1.Name = "label1";
            this.label1.Size = new System.Drawing.Size(250, 13);
            this.label1.TabIndex = 3;
            this.label1.Text = "Scanner de Músicas (Raiz + Subpastas de Bandas)";
            // 
            // btnOkClose
            // 
            this.btnOkClose.Enabled = false;
            this.btnOkClose.Location = new System.Drawing.Point(491, 12);
            this.btnOkClose.Name = "btnOkClose";
            this.btnOkClose.Size = new System.Drawing.Size(81, 30);
            this.btnOkClose.TabIndex = 4;
            this.btnOkClose.Text = "OK";
            this.btnOkClose.UseVisualStyleBackColor = true;
            this.btnOkClose.Click += new System.EventHandler(this.btnOkClose_Click_1);
            // 
            // ScannerForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(584, 388);
            this.Controls.Add(this.btnOkClose);
            this.Controls.Add(this.chkPaisDesconhecido);
            this.Controls.Add(this.btnNovoPais);
            this.Controls.Add(this.cmbPais);
            this.Controls.Add(this.lblPais);
            this.Controls.Add(this.label1);
            this.Controls.Add(this.txtLog);
            this.Controls.Add(this.progressBar1);
            this.Controls.Add(this.btnSelectFolder);
            this.Name = "ScannerForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "Scanner de MP3";
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        private System.Windows.Forms.Button btnSelectFolder;
        private System.Windows.Forms.ProgressBar progressBar1;
        private System.Windows.Forms.TextBox txtLog;
        private System.Windows.Forms.Label label1;
        private System.Windows.Forms.Label lblPais;
        private System.Windows.Forms.ComboBox cmbPais;
        private System.Windows.Forms.Button btnNovoPais;
        private System.Windows.Forms.CheckBox chkPaisDesconhecido;
        private System.Windows.Forms.Button btnOkClose;
    }
}
