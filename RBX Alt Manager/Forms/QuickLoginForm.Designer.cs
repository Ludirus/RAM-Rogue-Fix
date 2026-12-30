namespace RBX_Alt_Manager
{
    partial class QuickLoginForm
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        private void InitializeComponent()
        {
            this.TitleLabel = new System.Windows.Forms.Label();
            this.CodeLabel = new System.Windows.Forms.Label();
            this.InstructionsLabel = new System.Windows.Forms.Label();
            this.StatusLabel = new System.Windows.Forms.Label();
            this.CopyCodeButton = new System.Windows.Forms.Button();
            this.NewCodeButton = new System.Windows.Forms.Button();
            this.SuspendLayout();
            // 
            // TitleLabel
            // 
            this.TitleLabel.Location = new System.Drawing.Point(12, 12);
            this.TitleLabel.Name = "TitleLabel";
            this.TitleLabel.Size = new System.Drawing.Size(346, 16);
            this.TitleLabel.TabIndex = 0;
            this.TitleLabel.Text = "Your Code";
            this.TitleLabel.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            // 
            // CodeLabel
            // 
            this.CodeLabel.Cursor = System.Windows.Forms.Cursors.Hand;
            this.CodeLabel.Font = new System.Drawing.Font("Consolas", 24F, System.Drawing.FontStyle.Bold, System.Drawing.GraphicsUnit.Point, ((byte)(0)));
            this.CodeLabel.Location = new System.Drawing.Point(12, 32);
            this.CodeLabel.Name = "CodeLabel";
            this.CodeLabel.Size = new System.Drawing.Size(346, 46);
            this.CodeLabel.TabIndex = 1;
            this.CodeLabel.Tag = "UseControlFont";
            this.CodeLabel.Text = "------";
            this.CodeLabel.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            this.CodeLabel.Click += new System.EventHandler(this.CodeLabel_Click);
            // 
            // InstructionsLabel
            // 
            this.InstructionsLabel.Location = new System.Drawing.Point(15, 86);
            this.InstructionsLabel.Name = "InstructionsLabel";
            this.InstructionsLabel.Size = new System.Drawing.Size(340, 72);
            this.InstructionsLabel.TabIndex = 2;
            this.InstructionsLabel.Text = "1. On a phone or PC already signed in, open roblox.com/crossdevicelogin (or Settings > Quick Log In in the Roblox app).\r\n2. Enter the code above and confirm.\r\n3. Keep this window open: the account will be added automatically.";
            // 
            // StatusLabel
            // 
            this.StatusLabel.Location = new System.Drawing.Point(15, 164);
            this.StatusLabel.Name = "StatusLabel";
            this.StatusLabel.Size = new System.Drawing.Size(340, 32);
            this.StatusLabel.TabIndex = 3;
            this.StatusLabel.Text = "Asking Roblox for a code...";
            // 
            // CopyCodeButton
            // 
            this.CopyCodeButton.Enabled = false;
            this.CopyCodeButton.Location = new System.Drawing.Point(15, 204);
            this.CopyCodeButton.Name = "CopyCodeButton";
            this.CopyCodeButton.Size = new System.Drawing.Size(100, 25);
            this.CopyCodeButton.TabIndex = 4;
            this.CopyCodeButton.Text = "Copy Code";
            this.CopyCodeButton.UseVisualStyleBackColor = true;
            this.CopyCodeButton.Click += new System.EventHandler(this.CopyCodeButton_Click);
            // 
            // NewCodeButton
            // 
            this.NewCodeButton.Enabled = false;
            this.NewCodeButton.Location = new System.Drawing.Point(255, 204);
            this.NewCodeButton.Name = "NewCodeButton";
            this.NewCodeButton.Size = new System.Drawing.Size(100, 25);
            this.NewCodeButton.TabIndex = 5;
            this.NewCodeButton.Text = "New Code";
            this.NewCodeButton.UseVisualStyleBackColor = true;
            this.NewCodeButton.Click += new System.EventHandler(this.NewCodeButton_Click);
            // 
            // QuickLoginForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(370, 241);
            this.Controls.Add(this.NewCodeButton);
            this.Controls.Add(this.CopyCodeButton);
            this.Controls.Add(this.StatusLabel);
            this.Controls.Add(this.InstructionsLabel);
            this.Controls.Add(this.CodeLabel);
            this.Controls.Add(this.TitleLabel);
            this.FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            this.MaximizeBox = false;
            this.Name = "QuickLoginForm";
            this.ShowIcon = false;
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            this.Text = "Quick Login";
            this.FormClosing += new System.Windows.Forms.FormClosingEventHandler(this.QuickLoginForm_FormClosing);
            this.VisibleChanged += new System.EventHandler(this.QuickLoginForm_VisibleChanged);
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.Label TitleLabel;
        private System.Windows.Forms.Label CodeLabel;
        private System.Windows.Forms.Label InstructionsLabel;
        private System.Windows.Forms.Label StatusLabel;
        private System.Windows.Forms.Button CopyCodeButton;
        private System.Windows.Forms.Button NewCodeButton;
    }
}
