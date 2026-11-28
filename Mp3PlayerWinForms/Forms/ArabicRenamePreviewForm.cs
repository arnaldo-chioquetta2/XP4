using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using XP3.Services;

namespace XP3.Forms
{
    public sealed class ArabicRenamePreviewForm : Form
    {
        private readonly DataGridView _grid;

        public ArabicRenamePreviewForm(IList<ArabicRenamePreviewItem> items)
        {
            Text = "Simplificar nomes com letras árabes";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimumSize = new Size(760, 360);
            ClientSize = new Size(900, 500);
            ShowInTaskbar = false;

            int total = items?.Count ?? 0;
            int prontos = items?.Count(item => item != null && (item.CanRename || item.HasMetadataChanges)) ?? 0;
            int revisao = items?.Count(item => item != null && !item.CanRename &&
                (item.Status ?? string.Empty).IndexOf("REVISÃO", StringComparison.OrdinalIgnoreCase) >= 0) ?? 0;
            int cadastrados = items?.Count(item => item != null &&
                (item.Status ?? string.Empty).IndexOf("Já cadastrado", StringComparison.OrdinalIgnoreCase) >= 0) ?? 0;

            var resumo = new Label
            {
                Dock = DockStyle.Top,
                Height = 48,
                Padding = new Padding(10, 8, 10, 4),
                Text = $"Arquivos com escrita árabe: {total} | Prontos: {prontos} | Revisão manual: {revisao} | Já cadastrados: {cadastrados}"
            };

            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AutoGenerateColumns = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false,
                AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells
            };
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "ARQUIVO ORIGINAL", DataPropertyName = nameof(ArabicRenamePreviewItem.OriginalName), Width = 240 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "ARQUIVO SUGERIDO", DataPropertyName = nameof(ArabicRenamePreviewItem.SuggestedName), Width = 220 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "ARTISTA ORIGINAL", DataPropertyName = nameof(ArabicRenamePreviewItem.OriginalArtist), Width = 160 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "ARTISTA SUGERIDO", DataPropertyName = nameof(ArabicRenamePreviewItem.SuggestedArtist), Width = 160 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "TÍTULO ORIGINAL", DataPropertyName = nameof(ArabicRenamePreviewItem.OriginalTitle), Width = 160 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "TÍTULO SUGERIDO", DataPropertyName = nameof(ArabicRenamePreviewItem.SuggestedTitle), Width = 160 });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "SITUAÇÃO", DataPropertyName = nameof(ArabicRenamePreviewItem.Status), AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            _grid.DataSource = items;

            var confirmar = new Button
            {
                Text = "Confirmar renomeação",
                DialogResult = DialogResult.OK,
                AutoSize = true,
                Enabled = (items?.Count ?? 0) > 0
            };
            var cancelar = new Button
            {
                Text = "Cancelar",
                DialogResult = DialogResult.Cancel,
                AutoSize = true
            };
            var botoes = new FlowLayoutPanel
            {
                Dock = DockStyle.Bottom,
                Height = 48,
                FlowDirection = FlowDirection.RightToLeft,
                Padding = new Padding(8)
            };
            botoes.Controls.Add(cancelar);
            botoes.Controls.Add(confirmar);

            Controls.Add(_grid);
            Controls.Add(resumo);
            Controls.Add(botoes);
            AcceptButton = confirmar;
            CancelButton = cancelar;
        }
    }
}
