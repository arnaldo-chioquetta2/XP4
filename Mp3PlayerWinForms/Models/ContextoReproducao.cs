using System;
using System.Collections.Generic;

namespace XP3.Models
{
    internal enum TipoContextoReproducao
    {
        Escolha,
        Programacao
    }

    internal sealed class ContextoReproducao
    {
        public ContextoReproducao(TipoContextoReproducao tipo)
        {
            Tipo = tipo;
            Reset();
        }

        public TipoContextoReproducao Tipo { get; }
        public bool PossuiEstado { get; set; }
        public int PlaylistId { get; set; }
        public List<Track> Tracks { get; set; }
        public int TrackId { get; set; }
        public int CurrentIndex { get; set; }
        public TimeSpan Posicao { get; set; }
        public bool EstavaTocando { get; set; }
        public int SelectedIndex { get; set; }
        public int TopIndex { get; set; }

        public void Reset()
        {
            PossuiEstado = false;
            PlaylistId = -1;
            Tracks = new List<Track>();
            TrackId = -1;
            CurrentIndex = -1;
            Posicao = TimeSpan.Zero;
            EstavaTocando = false;
            SelectedIndex = -1;
            TopIndex = -1;
        }
    }
}
