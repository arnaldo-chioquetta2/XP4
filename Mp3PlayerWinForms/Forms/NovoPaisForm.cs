using System;
using System.Drawing;
using System.Windows.Forms;

namespace XP3.Forms
{
    internal sealed class NovoPaisForm : Form
    {
        private readonly TextBox _txtNome;

        public NovoPaisForm(IWin32Window owner)
        {
            Text = "Novo pa\u00eds";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(360, 125);

            var lblNome = new Label
            {
                AutoSize = true,
                Location = new Point(15, 18),
                Text = "Nome do pa\u00eds:"
            };

            _txtNome = new TextBox
            {
                Location = new Point(15, 42),
                Size = new Size(330, 23),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };

            var btnSalvar = new Button
            {
                DialogResult = DialogResult.OK,
                Location = new Point(183, 82),
                Size = new Size(75, 27),
                Text = "Salvar",
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right
            };
            btnSalvar.Click += btnSalvar_Click;

            var btnCancelar = new Button
            {
                DialogResult = DialogResult.Cancel,
                Location = new Point(270, 82),
                Size = new Size(75, 27),
                Text = "Cancelar",
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right
            };

            Controls.Add(lblNome);
            Controls.Add(_txtNome);
            Controls.Add(btnSalvar);
            Controls.Add(btnCancelar);
            AcceptButton = btnSalvar;
            CancelButton = btnCancelar;
            _txtNome.Focus();
        }

        public string NomePais => (_txtNome.Text ?? string.Empty).Trim();

        private void btnSalvar_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(NomePais))
            {
                MessageBox.Show(this, "Informe o nome do país.", "Novo país",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                DialogResult = DialogResult.None;
                _txtNome.Focus();
            }
        }
    }
}
