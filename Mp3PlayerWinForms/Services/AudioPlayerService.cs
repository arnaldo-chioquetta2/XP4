using Mp3PlayerWinForms.Services;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media;
using XP3.Data;
using XP3.Features.Programming;
using XP3.Models;

namespace XP3.Services
{
    public class AudioPlayerService : IDisposable
    {
        private enum MotivoInicioReproducao
        {
            NovaReproducao,
            RetomadaContexto
        }

        private float _volumeManual = AppSettings.InitialVolume;
        private float _fatorNormalizacaoAtual = 1.0f;
        private bool _normalizacaoAtiva;

        private const double LoudnessTargetLufs = -19.0;
        private const double LoudnessMaximumPositiveGainDb = 6.0;
        private const double LoudnessTruePeakCeilingDb = -1.0;

        // Voltamos para WaveOutEvent, que é a API mais compatível
        private WaveOutEvent _waveOut;
        private EventHandler<StoppedEventArgs> _playbackStoppedHandler;

        private WaveStream _audioFile;
        private MediaPlayer _mediaPlayer;
        private VolumeSampleProvider _volumeProvider;
        private EqualizerSampleProvider _equalizerProvider;
        private List<Track> _playlist;
        private int _currentIndex = -1;
        private int? _trackIdDaExecucaoCarregada;
        private long _playbackGeneration;
        private bool _isNextCallInitiated = false;
        private bool _manualNextRequested = false;
        private bool _handlingPlaybackStopped = false;
        private bool _suspensaoDeContextoEmAndamento;
        private string _ultimoErroInicioReproducao;
        public bool AplicarRegraPularPulado { get; set; } = true;

        public event EventHandler<Track> TrackChanged;
        public event EventHandler<Track> TrackFinishedNaturally;
        public event Action<int, int> TrackVezAtualizada;
        public event Action<int, DateTime> TrackHistoricoRegistrado;
        public event EventHandler<float[]> FftDataReceived;
        public event EventHandler<float[]> WaveformDataReceived;
        public event EventHandler<StereoWaveformData> StereoWaveformDataReceived;
        public event Action<int, double> TrackMaxVolMeasured;
        public event Action<string> StatusVolumeChanged;
        public event EventHandler<Tuple<Track, string>> PlaybackError;
        private SampleAggregator _aggregator;
        private bool _stereoVisualLogEmitido;

        private readonly ProgrammingRepository _progRepo;
        private bool _programacaoAtiva;

        // --- ADICIONAR ESTES CAMPOS ---
        private SilenceDetector _silenceDetector;
        private TrackRepository _trackRepo;

        // --- ADICIONAR ESTE EVENTO ---
        public event Action<string> OnStatusCueChanged;

        public int CurrentPlaylistId { get; set; } = -1;
        public bool TemporaryPlaybackContext { get; set; }
        public bool RepeatPlaylistAtEnd { get; set; } = true;

        public TimeSpan CurrentTime => _audioFile?.CurrentTime ?? TimeSpan.Zero;
        public TimeSpan TotalTime => _audioFile?.TotalTime ?? TimeSpan.Zero;
        public int CurrentIndex => _currentIndex;
        public bool IsPlaying => _waveOut?.PlaybackState == PlaybackState.Playing;
        public bool IsPaused => _waveOut?.PlaybackState == PlaybackState.Paused;
        public Track CurrentTrack => (_playlist != null && _currentIndex >= 0 && _currentIndex < _playlist.Count) ? _playlist[_currentIndex] : null;
        public int? CurrentPlaybackTrackId => _audioFile != null ? _trackIdDaExecucaoCarregada : null;
        public long PlaybackGeneration => _playbackGeneration;
        public bool ContainsTrackInPlaylist(int trackId) => _playlist != null && _playlist.Any(track => track != null && track.Id == trackId);

        // NOVO: Propriedade de controle de volume
        public float Volume
        {
            get => _volumeManual;
            set
            {
                _volumeManual = Math.Max(0.1f, Math.Min(1.0f, value));
                AplicarVolumeEfetivo();
            }
        }

        public bool NormalizacaoAtiva
        {
            get => _normalizacaoAtiva;
            set
            {
                if (_normalizacaoAtiva == value)
                    return;

                _normalizacaoAtiva = value;
                AplicarVolumeEfetivo();
            }
        }

        private void _mediaPlayer_MediaEnded(object sender, EventArgs e)
        {
            _fimNaturalDetectado = true;
            GravarLog($"[AUDIO/MAXVOL FLOW] MEDIA_ENDED currentTrackId={CurrentTrack?.Id.ToString() ?? "null"} trackIdMedindo={_trackIdMedindoMaxVol?.ToString() ?? "null"} maxMedido={_maxVolMedidoAtual:0.###}");
            //GravarLog("[NORM/MAXVOL] MediaEnded detectado; marcando fim natural.");
            NextAutomatico();
        }
        public bool TemMedicaoMaxVolPendente => _medindoMaxVolAtual && _trackIdMedindoMaxVol.HasValue;
        public int? TrackIdMedicaoMaxVolPendente => _trackIdMedindoMaxVol;

        public bool PersistirMedicaoMaxVolPendenteSeFimNatural(string origem)
        {
            if (!TemMedicaoMaxVolPendente)
                return false;

            bool fimNaturalPorFlag = _fimNaturalDetectado;
            bool fimNaturalPorPosicao = DetectarFimNaturalPorPosicao(null);
            bool fimNaturalFinal = fimNaturalPorFlag || fimNaturalPorPosicao;
            GravarLog($"[AUDIO/MAXVOL FLOW] STOPPED_ENTER currentTrackId={CurrentTrack?.Id.ToString() ?? "null"} trackIdMedindo={_trackIdMedindoMaxVol?.ToString() ?? "null"} medindo={_medindoMaxVolAtual} maxMedido={_maxVolMedidoAtual:0.###} fimNaturalFlag={fimNaturalPorFlag} fimNaturalPosicao={fimNaturalPorPosicao} fimNaturalFinal={fimNaturalFinal} vaiTrocarLista={origem}");

            if (!fimNaturalFinal)
            {
                GravarLog($"[AUDIO/MAXVOL FLOW] DECISION trackIdMedindo={_trackIdMedindoMaxVol?.ToString() ?? "null"} acao=DESCARTAR motivo={origem}-nao-natural");
                return false;
            }

            GravarLog($"[AUDIO/MAXVOL FLOW] DECISION trackIdMedindo={_trackIdMedindoMaxVol?.ToString() ?? "null"} acao=GRAVAR motivo={origem}");
            GravarMedicaoMaxVolAtualSeFimNatural();
            return true;
        }

        public bool RegistrarHistoricoMusicaSeFimNatural(string origem)
        {
            bool fimNaturalFlag = _fimNaturalDetectado;
            bool fimNaturalPosicao = DetectarFimNaturalPorPosicao(null);
            bool fimNaturalFinal = fimNaturalFlag || fimNaturalPosicao;
            bool fimPorCutFim = CurrentTrack != null && CurrentTrack.CutFim > 0 && DetectarFimNaturalPorPosicao(null);
            GravarLog($"[PLAY/PERSIST] FIM_DETECTADO trackId={CurrentTrack?.Id.ToString() ?? "null"} fimNaturalFlag={fimNaturalFlag} fimPorPosicao={fimNaturalPosicao} fimPorCutFim={fimPorCutFim} fimNaturalFinal={fimNaturalFinal} origem={origem}");
            GravarLog($"[HISTORICO FLOW] FIM_DETECTADO trackId={CurrentTrack?.Id.ToString() ?? "null"} fimNaturalFinal={fimNaturalFinal} origem={origem}");
            return RegistrarHistoricoSeFimNatural(CurrentTrack, fimNaturalFinal, origem);
        }

        private bool RegistrarHistoricoSeFimNatural(Track track, bool fimNaturalFinal, string origem)
        {
            if (!fimNaturalFinal)
            {
                GravarLog($"[HISTORICO FLOW] NAO_REGISTRAR motivo=FimNaoNatural origem={origem}");
                return false;
            }

            if (track == null || track.Id <= 0)
            {
                GravarLog("[HISTORICO FLOW] NAO_REGISTRAR motivo=FaixaInvalida");
                return false;
            }

            MarcarExecucaoComoFinalizada(track);

            if (_historicoRegistradoNestaReproducao && _trackIdHistoricoReproducaoAtual == track.Id)
            {
                GravarLog($"[HISTORICO FLOW] DUPLICIDADE_EVITADA trackId={track.Id}");
                return false;
            }

            int? listaId = _playlistIdHistoricoReproducaoAtual;
            GravarLog($"[HISTORICO FLOW] REGISTRAR trackId={track.Id} lista={(listaId.HasValue ? listaId.Value.ToString() : "NULL")} origem={origem}");
            GravarLog($"[PLAY/PERSIST] HIST_CHAMAR trackId={track.Id} listaId={(listaId.HasValue ? listaId.Value.ToString() : "NULL")} origem={origem}");
            try
            {
                DateTime dataConclusao = DateTime.Now;
                _trackRepo.RegistrarHistoricoMusicaTocada(track.Id, dataConclusao, listaId);
                GravarLog($"[PLAY/PERSIST] HIST_OK trackId={track.Id}");
                GravarLog($"[HIST/ULTIMA] REGISTRADA trackId={track.Id} dataConclusao={dataConclusao:yyyy-MM-dd HH:mm:ss}");
                _historicoRegistradoNestaReproducao = true;
                track.UltimaConclusaoEm = dataConclusao;
                NotificarHistoricoRegistrado(track.Id, dataConclusao);
                return true;
            }
            catch (Exception ex)
            {
                GravarLog($"[PLAY/PERSIST] HIST_ERRO trackId={track.Id} ex={ex}");
                return false;
            }
        }

        private void RegistrarInicioReproducao(Track track, string origem)
        {
            if (track == null || track.Id <= 0)
            {
                GravarLog("[PLAY/PERSIST] TOCOU_ERRO motivo=FaixaInvalida");
                return;
            }

            DateTime agora = DateTime.Now;
            RegistrarExecucaoNoLog(track, agora);
            GravarLog($"[PLAY/PERSIST] TOCOU_CHAMAR trackId={track.Id} origem={origem}");
            try
            {
                int? listaId = CurrentPlaylistId > 0 ? (int?)CurrentPlaylistId : null;
                int novaVez = _trackRepo.TocouRetornandoVez(track.Id, agora, listaId);
                track.Vez = novaVez;
                track.LastPlayedAt = agora;
                NotificarTrackVezAtualizada(track.Id, novaVez);
                GravarLog($"[PLAY/PERSIST] TOCOU_OK trackId={track.Id} vezNova={novaVez} ultima={agora:yyyy-MM-dd HH:mm:ss}");
            }
            catch (Exception ex)
            {
                GravarLog($"[PLAY/PERSIST] TOCOU_ERRO trackId={track.Id} ex={ex}");
            }
        }

        public static string ObterCaminhoLogExecucoes()
        {
            string pastaBanco = Path.GetDirectoryName(AppConfig.DatabasePath);
            if (string.IsNullOrWhiteSpace(pastaBanco))
                pastaBanco = AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(pastaBanco, "log_execucoes_musicas.txt");
        }

        private void RegistrarExecucaoNoLog(Track track, DateTime inicio)
        {
            if (track == null || string.IsNullOrWhiteSpace(track.FilePath)) return;

            try
            {
                string caminhoMusica = Path.GetFullPath(track.FilePath);
                string prefixo = inicio.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + " | ";
                string linha = prefixo + MarcadorFinalNao + " | " + caminhoMusica + Environment.NewLine;
                byte[] bytes = Utf8SemBOM.GetBytes(linha);

                lock (_logExecucoesLock)
                {
                    string caminhoLog = ObterCaminhoLogExecucoes();
                    using (var stream = new FileStream(caminhoLog, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite))
                    {
                        stream.Seek(0, SeekOrigin.End);
                        long inicioLinha = stream.Position;
                        stream.Write(bytes, 0, bytes.Length);
                        stream.Flush(true);
                        _logExecucaoFinalOffset = inicioLinha + Utf8SemBOM.GetByteCount(prefixo);
                    }

                    _logExecucaoTrackIdAtual = track.Id;
                    _logExecucaoFinalizada = false;
                }
            }
            catch (Exception ex)
            {
                GravarLog($"[EXECUCOES] Falha ao registrar inicio trackId={track.Id}: {ex.Message}");
                _logExecucaoFinalOffset = -1;
                _logExecucaoTrackIdAtual = null;
                _logExecucaoFinalizada = false;
            }
        }

        private void AssociarExecucaoLogExistente(Track track)
        {
            if (track == null || string.IsNullOrWhiteSpace(track.FilePath)) return;
            if (_logExecucaoTrackIdAtual == track.Id && _logExecucaoFinalOffset >= 0) return;

            try
            {
                string caminhoMusica = Path.GetFullPath(track.FilePath);
                string sufixo = " | " + MarcadorFinalNao + " | " + caminhoMusica;
                string caminhoLog = ObterCaminhoLogExecucoes();
                if (!File.Exists(caminhoLog)) return;

                lock (_logExecucoesLock)
                {
                    byte[] bytes = File.ReadAllBytes(caminhoLog);
                    int inicioLinha = 0;
                    long? offsetEncontrado = null;
                    for (int i = 0; i <= bytes.Length; i++)
                    {
                        if (i != bytes.Length && bytes[i] != (byte)'\n') continue;
                        int tamanho = i - inicioLinha;
                        if (tamanho > 0 && bytes[inicioLinha + tamanho - 1] == (byte)'\r') tamanho--;
                        string linha = Utf8SemBOM.GetString(bytes, inicioLinha, tamanho);
                        if (linha.EndsWith(sufixo, StringComparison.Ordinal))
                        {
                            int marcador = linha.IndexOf(MarcadorFinalNao, StringComparison.Ordinal);
                            offsetEncontrado = inicioLinha + Utf8SemBOM.GetByteCount(linha.Substring(0, marcador));
                        }
                        inicioLinha = i + 1;
                    }

                    if (offsetEncontrado.HasValue)
                    {
                        _logExecucaoFinalOffset = offsetEncontrado.Value;
                        _logExecucaoTrackIdAtual = track.Id;
                        _logExecucaoFinalizada = false;
                    }
                }
            }
            catch (Exception ex)
            {
                GravarLog($"[EXECUCOES] Falha ao associar retomada trackId={track.Id}: {ex.Message}");
            }
        }

        private void MarcarExecucaoComoFinalizada(Track track)
        {
            if (track == null || _logExecucaoFinalizada || _logExecucaoTrackIdAtual != track.Id || _logExecucaoFinalOffset < 0)
                return;

            try
            {
                lock (_logExecucoesLock)
                {
                    using (var stream = new FileStream(ObterCaminhoLogExecucoes(), FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
                    {
                        stream.Seek(_logExecucaoFinalOffset, SeekOrigin.Begin);
                        byte[] marcador = Utf8SemBOM.GetBytes(MarcadorFinalSim);
                        stream.Write(marcador, 0, marcador.Length);
                        stream.Flush(true);
                    }
                    _logExecucaoFinalizada = true;
                }
            }
            catch (Exception ex)
            {
                GravarLog($"[EXECUCOES] Falha ao marcar final trackId={track.Id}: {ex.Message}");
            }
        }
        public void SetPlaylist(List<Track> tracks)
        {
            _playlist = tracks ?? new List<Track>();
            if (_playlist.Count == 0)
            {
                _currentIndex = -1;
                _isNextCallInitiated = false;
                _manualNextRequested = false;
                _fimNaturalDetectado = false;
                GravarLog("[AUDIO] Playlist interna vazia; CurrentTrack limpo.");
                return;
            }

            ReconciliarIndiceComTrackEmReproducao("SetPlaylist");
        }

        public bool SincronizarRemocaoNaturalAEscolher(int trackId, List<Track> tracks)
        {
            int indiceAnterior = _playlist == null
                ? -1
                : _playlist.FindIndex(track => track != null && track.Id == trackId);
            bool eraFaixaDaExecucao = _trackIdDaExecucaoCarregada == trackId;
            _playlist = tracks ?? new List<Track>();

            if (_playlist.Count == 0)
            {
                _currentIndex = -1;
            }
            else if (eraFaixaDaExecucao)
            {
                // A próxima faixa ocupa o índice da removida; manter o cursor uma posição antes.
                _currentIndex = indiceAnterior <= 0 ? -1 : indiceAnterior - 1;
            }
            else
            {
                ReconciliarIndiceComTrackEmReproducao("AEscolherFimNatural");
            }

            GravarLog($"[AE-FIM-NATURAL] Evento=IndiceSincronizado TrackId={trackId} IndiceAnterior={indiceAnterior} CurrentIndex={_currentIndex} Quantidade={_playlist.Count} ExecucaoAtual={eraFaixaDaExecucao}");
            return eraFaixaDaExecucao;
        }

        public bool ReconciliarIndiceComTrackEmReproducao(string origem)
        {
            if (_audioFile == null || !_trackIdDaExecucaoCarregada.HasValue || _playlist == null)
                return false;

            int trackIdAtual = _trackIdDaExecucaoCarregada.Value;
            int indiceAntes = _currentIndex;
            int indiceDepois = _playlist.FindIndex(track => track != null && track.Id == trackIdAtual);
            if (indiceDepois < 0)
            {
                GravarLog($"[INDEX-SYNC] Origem={origem} TrackIdAtual={trackIdAtual} IndiceAntes={indiceAntes} IndiceDepois=nao-encontrado");
                return false;
            }

            _currentIndex = indiceDepois;
            GravarLog($"[INDEX-SYNC] Origem={origem} TrackIdAtual={trackIdAtual} IndiceAntes={indiceAntes} IndiceDepois={indiceDepois}");
            return true;
        }

        public bool AtualizarPlaylistPreservandoTrackAtual(List<Track> tracks, int? trackIdAtual)
        {
            _playlist = tracks ?? new List<Track>();
            if (_playlist.Count == 0)
            {
                _currentIndex = -1;
                return false;
            }

            if (!trackIdAtual.HasValue)
                return false;

            int novoIndice = _playlist.FindIndex(track => track != null && track.Id == trackIdAtual.Value);
            if (novoIndice < 0)
                return false;

            _currentIndex = novoIndice;
            return true;
        }

        public void PararPorRemocaoManual(string origem)
        {
            Track track = CurrentTrack;
            GravarLog($"[REMOVE FLOW] Parando player por remocao manual trackId={track?.Id.ToString() ?? "null"} origem={origem}");
            LogService.GravarEventoDiagnostico($"[AE-REPRODUCAO] Evento=ApagarFaixaAtual TrackId={CurrentPlaybackTrackId?.ToString() ?? "null"} Geracao={_playbackGeneration} Indice={_currentIndex} PosicaoMs={CurrentTime.TotalMilliseconds:0} DuracaoMs={TotalTime.TotalMilliseconds:0} Origem={origem}");
            _fimNaturalDetectado = false;
            _isNextCallInitiated = false;
            _manualNextRequested = false;
            DescartarMedicaoMaxVolAtual("RemocaoManual");
            GravarLog("[HISTORICO FLOW] NAO_REGISTRAR motivo=RemocaoManual");
            Stop();
            _currentIndex = -1;
        }

        private readonly ProgrammingService _progService = new ProgrammingService();

        public event EventHandler<int> SolicitarTrocaDePlaylist;
        public event EventHandler<int> SolicitarRetornoNormalAposFimNatural;
        public bool RetornoAposFimNaturalEmAndamento { get; private set; }

        public void SolicitarTrocaDePlaylistAposFimNatural(int playlistId)
        {
            if (playlistId > 0)
            {
                _trocaPlaylistAposFimNaturalPendente = playlistId;
                GravarLog("[SCAN] troca para playlist " + playlistId + " pendente para fim natural.");
            }
        }

        //private readonly SilenceDetector _silenceDetector = new SilenceDetector();
        //private readonly TrackRepository _trackRepo = new TrackRepository();

        // Limiar de silêncio: 0.01f costuma ser excelente para ignorar chiados e 
        // detectar o início real da música.
        private const float SilenceThreshold = 0.01f;

        // --- NOVIDADE: Variáveis de controle de agendamento ---
        private int? _lastKnownScheduledPlaylistId = null;
        private bool _userOverriddenProgrammedPlaylist = false;
        private bool _retornoProgramacaoPendente;
        private int? _trocaPlaylistAposFimNaturalPendente;
        // ----------------------------------------------------
        private bool _medindoMaxVolAtual;
        private double _maxVolMedidoAtual;
        private int? _trackIdMedindoMaxVol;
        private DateTime _ultimaNotificacaoMaxVol = DateTime.MinValue;
        private DateTime _ultimaLogPeakRecebido = DateTime.MinValue;
        private bool _fimNaturalDetectado;
        private bool _historicoRegistradoNestaReproducao;
        private int? _trackIdHistoricoReproducaoAtual;
        private int? _playlistIdHistoricoReproducaoAtual;
        private readonly object _logExecucoesLock = new object();
        private long _logExecucaoFinalOffset = -1;
        private int? _logExecucaoTrackIdAtual;
        private bool _logExecucaoFinalizada;
        private static readonly Encoding Utf8SemBOM = new UTF8Encoding(false);
        private const string MarcadorFinalNao = "FINAL=NAO";
        private const string MarcadorFinalSim = "FINAL=SIM";
        private const double MaxVolInvalidLegacyThreshold = 10d;

        private bool ListaAtualEhAEscolher()
        {
            if (TemporaryPlaybackContext)
                return false;

            try
            {
                if (_trackRepo == null || CurrentPlaylistId <= 0)
                    return false;

                string nomeLista = _trackRepo.GetPlaylistName(CurrentPlaylistId);
                return string.Equals(nomeLista, "AESCOLHER", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private bool ListaAtualEhAEscolher(int playlistId)
        {
            try
            {
                if (_trackRepo == null || playlistId <= 0)
                    return false;

                return string.Equals(_trackRepo.GetPlaylistName(playlistId), "AESCOLHER", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private bool MusicaJaTemCueDefinido(Track track)
        {
            if (track == null)
                return false;

            return track.CutIni >= 0 && track.CutFim >= 0;
        }

        //public event Action<string> OnStatusCueChanged;

        public void SolicitarRetornoProgramacao()
        {
            _retornoProgramacaoPendente = true;
            _userOverriddenProgrammedPlaylist = false;
            GravarLog("[PROGRAMACAO] retorno solicitado");
        }

        public void CancelarRetornoProgramacao()
        {
            if (!_retornoProgramacaoPendente)
                return;

            _retornoProgramacaoPendente = false;
            GravarLog("[PROGRAMACAO] retorno pendente cancelado");
        }
        public bool ProgramacaoAtiva
        {
            get => _programacaoAtiva;
            set
            {
                _programacaoAtiva = value;
                _progRepo.SalvarEstadoProgramacao(value);
                GravarLog($"[PLAYER] Programação alterada para: {(value ? "LIGADA" : "DESLIGADA")}");
            }
        }

        public AudioPlayerService()
        {
            // 1. O que já era seu (Git)
            _mediaPlayer = new MediaPlayer();
            _playlist = new List<Track>();
            _mediaPlayer.MediaEnded += _mediaPlayer_MediaEnded;

            // 2. Os motores para o AUTO-CUE (Essenciais para o que fizemos hoje)
            _silenceDetector = new SilenceDetector(); // O "ouvido" do programa
            _trackRepo = new TrackRepository();       // O "escritor" do banco

            // 3. Sua lógica de programação (Fase 3.1)
            _progRepo = new ProgrammingRepository();
            SincronizarConfiguracoesIniciais();

            // 4. Logs e Debug
            try { File.Delete("debug_audio_log.txt"); } catch { }
            GravarLog("=== INICIANDO SERVIÇO DE ÁUDIO (WAVEOUT + AUTO-CUE) ===");
        }

        private void SincronizarConfiguracoesIniciais()
        {
            try
            {
                var config = _progRepo.ObterConfiguracao();
                _programacaoAtiva = config.ProgramacaoAtiva;
                GravarLog($"[PLAYER] Configuração inicial carregada: {(_programacaoAtiva ? "Ativa" : "Inativa")}");
            }
            catch (Exception ex)
            {
                GravarLog($"[ERRO] Falha ao sincronizar config inicial: {ex.Message}");
                _programacaoAtiva = false;
            }
        }

        private void GravarLog(string mensagem)
        {
            try
            {
                string caminho = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "debug_audio_log.txt");
                File.AppendAllText(caminho, $"{DateTime.Now:HH:mm:ss.fff}: {mensagem}{Environment.NewLine}");
                if (mensagem != null && (mensagem.Contains("[INDEX-SYNC]") || mensagem.Contains("[AE-FIM-NATURAL]") || mensagem.Contains("[AE-RETORNO-PROGRAMACAO]")))
                    System.Diagnostics.Debug.WriteLine(mensagem);
            }
            catch { }
        }

        // METODO: ObterPlaylistProgramadaAtual
        // MOTIVO: Permite ao startup decidir se deve retomar um contexto salvo
        // sem carregar playlist nem iniciar reprodução.
        public int? ObterPlaylistProgramadaAtual()
        {
            if (!_programacaoAtiva)
                return null;

            var todasProgramacoes = _progRepo.ListarProgramacao();
            int? idPlaylistProgramada = _progService.SugerirPlaylistPorHorario(todasProgramacoes);
            _lastKnownScheduledPlaylistId = idPlaylistProgramada;
            return idPlaylistProgramada;
        }

        // METODO: ForcarVerificacaoProgramacao
        // VERSÃO: 1.0
        // MOTIVO: Usado no startup ou ao ligar o botão Auto para carregar a lista correta imediatamente.
        public void ForcarVerificacaoProgramacao()
        {
            int? idPlaylistProgramada = ObterPlaylistProgramadaAtual();

            // Se existe uma lista ideal para agora, e ela for diferente da que está aberta
            if (idPlaylistProgramada.HasValue && idPlaylistProgramada.Value != CurrentPlaylistId)
            {
                GravarLog($"[AGENDADOR] Correção Imediata! Carregando a lista {idPlaylistProgramada.Value} apropriada para agora.");

                // Dispara o evento para a tela Inicial carregar as músicas
                SolicitarTrocaDePlaylist?.Invoke(this, idPlaylistProgramada.Value);
            }
        }

        public void SetPosition(double percentage)
        {
            if (_audioFile != null)
            {
                _audioFile.CurrentTime = TimeSpan.FromSeconds(_audioFile.TotalTime.TotalSeconds * percentage);
            }
        }

        private int ObterIndiceDispositivoWaveOut()
        {
            GravarLog("--- Buscando Caixas de Som Definitivas ---");
            int waveOutCount = WaveOut.DeviceCount;

            // TENTATIVA 1: O Tiro Certo (Procura estritamente por USB ou Alto-falantes)
            for (int i = 0; i < waveOutCount; i++)
            {
                try
                {
                    var caps = WaveOut.GetCapabilities(i);
                    string nomeLower = caps.ProductName.ToLower();

                    // Se tem "usb" ou "alto-falante" no nome, não tem erro, é a sua caixa de som!
                    if (nomeLower.Contains("usb") || nomeLower.Contains("alto-falante"))
                    {
                        GravarLog($" -> ALVO DETECTADO COM SUCESSO (ID {i}): {caps.ProductName}");
                        return i;
                    }
                }
                catch { }
            }

            // TENTATIVA 2: Se por acaso o USB for desconectado, pega qualquer coisa que NÃO seja TV
            for (int i = 0; i < waveOutCount; i++)
            {
                try
                {
                    var caps = WaveOut.GetCapabilities(i);
                    string nomeLower = caps.ProductName.ToLower();

                    // Rejeita ativamente Philips, placas de vídeo (Nvidia/AMD) e cabos Display/HDMI
                    if (!nomeLower.Contains("nvidia") && !nomeLower.Contains("philips")
                        && !nomeLower.Contains("amd") && !nomeLower.Contains("display"))
                    {
                        GravarLog($" -> USANDO POR ELIMINAÇÃO (ID {i}): {caps.ProductName}");
                        return i;
                    }
                }
                catch { }
            }

            // TENTATIVA 3: Se der pane total, usa o Padrão do Windows
            GravarLog("*** CAIXAS NÃO ENCONTRADAS. USANDO PADRÃO DO WINDOWS (-1) ***");
            return -1;
        }

        public void Play(int index) => Play(index, false, true); // Atualizar esta linha
        public bool PlayFromBeginning(int index)
        {
            return IniciarReproducao(
                index,
                true,
                true,
                false,
                MotivoInicioReproducao.NovaReproducao,
                TimeSpan.Zero,
                true,
                true);
        }

        public void PlayFromPosition(int index, TimeSpan position, bool isUserInitiated, bool resumePlaying)
        {
            ResumeContextFromPosition(index, position, resumePlaying);
        }

        public void PlayAutomatico(int index, bool ignorarBloqueio24Horas = false)
        {
            GravarLog($"[PLAY_AUTO] Solicitado index={index}; ignorar24h={ignorarBloqueio24Horas}; aplicarPular={AplicarRegraPularPulado}; playlistCount={_playlist?.Count ?? 0}");
            Track solicitado = _playlist != null && index >= 0 && index < _playlist.Count ? _playlist[index] : null;
            LogService.GravarEventoDiagnostico($"[AE-REPRODUCAO] Evento=PlaySolicitado TrackId={solicitado?.Id.ToString() ?? "null"} Geracao={_playbackGeneration + 1} Indice={index} PosicaoMs={CurrentTime.TotalMilliseconds:0} DuracaoMs={TotalTime.TotalMilliseconds:0} Origem=AUTOMATICO");

            if (_playlist == null || _playlist.Count == 0)
            {
                GravarLog("[PLAY_AUTO] Ignorado: playlist vazia ou nula.");
                return;
            }

            if (AplicarRegraPularPulado)
            {
                TocarProximaFaixaValida(index);
                return;
            }

            Play(index, ignorarBloqueio24Horas, false, true);
        }

        public void Play(int index, bool ignorarBloqueio24Horas = false, bool isUserInitiated = false, bool pularPuladoJaProcessado = false)
        {
            IniciarReproducao(
                index,
                ignorarBloqueio24Horas,
                isUserInitiated,
                pularPuladoJaProcessado,
                MotivoInicioReproducao.NovaReproducao,
                TimeSpan.Zero,
                true,
                false,
                true);
        }

        public bool TryPlayTrackById(
            int trackId,
            int indiceVisual,
            bool ignorarBloqueio24Horas = false,
            List<Track> playlistAtual = null)
        {
            return TryPlayTrackById(trackId, indiceVisual, ignorarBloqueio24Horas, playlistAtual, out _);
        }

        public bool TryPlayTrackById(
            int trackId,
            int indiceVisual,
            bool ignorarBloqueio24Horas,
            List<Track> playlistAtual,
            out string motivoFalha)
        {
            motivoFalha = null;
            int indiceAntes = _currentIndex;
            int? trackAnteriorId = CurrentPlaybackTrackId;
            TimeSpan posicaoAnterior = CurrentTime;
            bool anteriorEstavaTocando = IsPlaying;
            bool anteriorEstavaPausado = IsPaused;
            int indiceReal = _playlist == null
                ? -1
                : _playlist.FindIndex(track => track != null && track.Id == trackId);
            Track trackVisual = playlistAtual?.FirstOrDefault(track => track != null && track.Id == trackId);

            if (playlistAtual != null && trackVisual == null)
            {
                motivoFalha = "A música selecionada não está sincronizada com a lista de reprodução.";
                GravarLog($"[INDEX-SYNC] Origem=DoubleClick TrackId={trackId} IndiceVisual={indiceVisual} IndicePlayerAntes={indiceAntes} IndicePlayerDepois=nao-encontrado Motivo=TrackIdAusenteNaListaVisual");
                return false;
            }

            Track trackClicada = trackVisual ?? (indiceReal >= 0 ? _playlist[indiceReal] : null);
            if (trackClicada == null)
            {
                motivoFalha = "A música selecionada não está sincronizada com a lista de reprodução.";
                GravarLog($"[INDEX-SYNC] Origem=DoubleClick TrackId={trackId} IndiceVisual={indiceVisual} IndicePlayerAntes={indiceAntes} IndicePlayerDepois=nao-encontrado Motivo=TrackIdAusente");
                return false;
            }

            if (string.IsNullOrWhiteSpace(trackClicada.FilePath) || !File.Exists(trackClicada.FilePath))
            {
                motivoFalha = "O arquivo desta música não foi encontrado no caminho cadastrado.";
                GravarLog($"[INDEX-SYNC] Origem=DoubleClick TrackId={trackId} IndiceVisual={indiceVisual} IndicePlayerAntes={indiceAntes} IndicePlayerDepois={indiceAntes} Motivo=ArquivoAusente Caminho={trackClicada.FilePath ?? ""}");
                return false;
            }

            // Abra o arquivo antes de IniciarReproducao, que para o áudio atual.
            try
            {
                using (var leitorValidacao = new MediaFoundationReader(trackClicada.FilePath))
                {
                    // Duration cadastrada não é critério de validade; a abertura do decoder é.
                }
            }
            catch (Exception ex)
            {
                motivoFalha = "O arquivo foi localizado, mas o player não conseguiu abri-lo: " + ex.Message;
                GravarLog($"[AE-DUPLO-CLIQUE] Evento=ValidacaoAudio TrackId={trackId} Resultado=FALHA Tipo={ex.GetType().Name} Motivo={ex.Message}");
                return false;
            }

            if (indiceReal < 0)
            {
                SetPlaylist(playlistAtual);
                indiceReal = _playlist.FindIndex(track => track != null && track.Id == trackId);
            }
            else if (trackVisual != null)
            {
                // A lista exibida contém a identidade selecionada; atualiza o objeto pelo TrackId,
                // sem inferir a faixa a partir do índice visual.
                _playlist[indiceReal] = trackVisual;
            }

            if (indiceReal < 0)
            {
                motivoFalha = "A música selecionada não está sincronizada com a lista de reprodução.";
                GravarLog($"[INDEX-SYNC] Origem=DoubleClick TrackId={trackId} IndiceVisual={indiceVisual} IndicePlayerAntes={indiceAntes} IndicePlayerDepois=nao-encontrado Motivo=FalhaAoSincronizarLista");
                return false;
            }

            // A escolha manual sempre parte da identidade da faixa, nunca da linha visual.
            _currentIndex = indiceReal;
            bool iniciou = IniciarReproducao(
                indiceReal,
                ignorarBloqueio24Horas,
                true,
                false,
                MotivoInicioReproducao.NovaReproducao,
                TimeSpan.Zero,
                true,
                false,
                true);
            if (!iniciou && trackAnteriorId.HasValue
                && (anteriorEstavaTocando || anteriorEstavaPausado)
                && CurrentPlaybackTrackId != trackAnteriorId)
            {
                int indiceAnterior = _playlist == null
                    ? -1
                    : _playlist.FindIndex(track => track != null && track.Id == trackAnteriorId.Value);
                if (indiceAnterior >= 0)
                {
                    try
                    {
                        Stop();
                        _currentIndex = indiceAnterior;
                        bool restaurado = ResumeContextFromTrackId(
                            trackAnteriorId.Value,
                            posicaoAnterior,
                            anteriorEstavaTocando);
                        GravarLog($"[AE-DUPLO-CLIQUE] Evento=Rollback TrackId={trackAnteriorId.Value} PosicaoMs={posicaoAnterior.TotalMilliseconds:0} Tocando={anteriorEstavaTocando} Restaurado={restaurado}");
                    }
                    catch (Exception exRollback)
                    {
                        GravarLog($"[AE-DUPLO-CLIQUE] Evento=Rollback TrackId={trackAnteriorId.Value} Restaurado=False Motivo={exRollback.Message}");
                    }
                }
            }
            if (!iniciou)
                motivoFalha = string.IsNullOrWhiteSpace(_ultimoErroInicioReproducao)
                    ? "O player não confirmou o início da música selecionada."
                    : "O player não conseguiu iniciar o arquivo: " + _ultimoErroInicioReproducao;

            bool estadoSincronizado = iniciou &&
                CurrentPlaybackTrackId == trackId &&
                CurrentTrack != null &&
                CurrentTrack.Id == trackId &&
                _playlist != null &&
                _currentIndex >= 0 &&
                _currentIndex < _playlist.Count &&
                _playlist[_currentIndex] != null &&
                _playlist[_currentIndex].Id == trackId;
            string currentIndexTrackId = _playlist != null && _currentIndex >= 0 && _currentIndex < _playlist.Count
                ? (_playlist[_currentIndex]?.Id.ToString() ?? "null")
                : "null";
            GravarLog($"[INDEX-SYNC] Origem=DoubleClick TrackId={trackId} IndiceVisual={indiceVisual} IndicePlayerAntes={indiceAntes} IndicePlayerDepois={_currentIndex} CurrentPlaybackTrackId={CurrentPlaybackTrackId?.ToString() ?? "null"} CurrentTrackId={CurrentTrack?.Id.ToString() ?? "null"} CurrentIndexTrackId={currentIndexTrackId} Sincronizado={estadoSincronizado}");
            if (iniciou && !estadoSincronizado)
                GravarLog($"[INDEX-SYNC] ERRO Origem=DoubleClick TrackIdEsperado={trackId} CurrentIndex={_currentIndex} CurrentPlaybackTrackId={CurrentPlaybackTrackId?.ToString() ?? "null"} CurrentTrackId={CurrentTrack?.Id.ToString() ?? "null"} CurrentIndexTrackId={currentIndexTrackId}");

            return iniciou;
        }

        public bool ResumeContextFromTrackId(int trackId, TimeSpan position, bool shouldPlay)
        {
            int index = _playlist == null ? -1 : _playlist.FindIndex(track => track != null && track.Id == trackId);
            if (index < 0)
            {
                GravarLog($"[CONTEXTO] Retomada ignorada: trackId={trackId} nao pertence a playlist atual.");
                return false;
            }

            GravarLog($"[CONTEXTO] Retomada por TrackId trackId={trackId} index={index}.");
            return ResumeContextFromPosition(index, position, shouldPlay);
        }

        public bool EnsureStartupPlayback(int expectedTrackId)
        {
            if (expectedTrackId <= 0 || _audioFile == null || _waveOut == null
                || _trackIdDaExecucaoCarregada != expectedTrackId)
            {
                GravarLog($"[STARTUP-AUTOPLAY] Evento=Falha Etapa=Confirmacao TrackId={expectedTrackId} Motivo=FaixaNaoCarregadaNoPlayer");
                return false;
            }

            try
            {
                if (_waveOut.PlaybackState != PlaybackState.Playing)
                    _waveOut.Play();
                bool tocando = _waveOut.PlaybackState == PlaybackState.Playing
                    && CurrentPlaybackTrackId == expectedTrackId;
                GravarLog($"[STARTUP-AUTOPLAY] Evento=Confirmacao TrackId={expectedTrackId} Sucesso={tocando} Estado={(tocando ? "PLAYING" : _waveOut.PlaybackState.ToString().ToUpperInvariant())}");
                return tocando;
            }
            catch (Exception ex)
            {
                GravarLog($"[STARTUP-AUTOPLAY] Evento=Falha Etapa=Play TrackId={expectedTrackId} Motivo={ex.Message}");
                return false;
            }
        }

        public bool ResumeContextFromPosition(int index, TimeSpan position, bool shouldPlay)
        {
            if (_playlist == null || index < 0 || index >= _playlist.Count)
            {
                GravarLog($"[CONTEXTO] Retomada ignorada: indice invalido {index}.");
                return false;
            }

            if (_waveOut != null || _audioFile != null)
            {
                GravarLog("[CONTEXTO] Retomada ignorada: existe audio ativo que deve ser suspenso antes.");
                return false;
            }

            return IniciarReproducao(
                index,
                false,
                false,
                true,
                MotivoInicioReproducao.RetomadaContexto,
                position,
                shouldPlay);
        }

        public bool SuspendContextPlayback()
        {
            if (_audioFile == null || CurrentTrack == null)
            {
                return false;
            }

            TimeSpan position = CurrentTime;
            bool estavaTocando = IsPlaying;
            bool estavaPausado = IsPaused;
            _suspensaoDeContextoEmAndamento = true;

            try
            {
                _fimNaturalDetectado = false;
                _isNextCallInitiated = false;
                _manualNextRequested = false;
                DescartarMedicaoMaxVolAtual("SuspensaoContexto");

                if (_waveOut != null)
                {
                    if (_playbackStoppedHandler != null)
                        _waveOut.PlaybackStopped -= _playbackStoppedHandler;
                    _waveOut.Stop();
                    _waveOut.Dispose();
                    _waveOut = null;
                    _playbackStoppedHandler = null;
                }

                _audioFile.Dispose();
                _audioFile = null;
                _equalizerProvider = null;
                _volumeProvider = null;
                GravarLog($"[CONTEXTO] Suspenso index={_currentIndex} posMs={position.TotalMilliseconds:0} tocando={estavaTocando} pausado={estavaPausado}.");
                return true;
            }
            catch (Exception ex)
            {
                GravarLog($"[CONTEXTO] Falha ao suspender: {ex.Message}");
                return false;
            }
            finally
            {
                _suspensaoDeContextoEmAndamento = false;
            }
        }

        private bool IniciarReproducao(
            int index,
            bool ignorarBloqueio24Horas,
            bool isUserInitiated,
            bool pularPuladoJaProcessado,
            MotivoInicioReproducao motivoInicio,
            TimeSpan position,
            bool shouldPlay,
            bool iniciarNoInicioAbsoluto = false,
            bool exigirFaixaExata = false)
        {
            _ultimoErroInicioReproducao = null;
            bool retomadaContexto = motivoInicio == MotivoInicioReproducao.RetomadaContexto;
            GravarLog($"[PLAY] Solicitado index={index}; ignorar24h={ignorarBloqueio24Horas}; usuario={isUserInitiated}; playlistCount={_playlist?.Count ?? 0}; currentIndex={_currentIndex}");
            if (!retomadaContexto)
            {
                GravarLog($"[AUDIO/MAXVOL FLOW] PLAY_START novoTrackId={(_playlist != null && index >= 0 && index < _playlist.Count ? _playlist[index].Id.ToString() : "null")} medicaoPendente={TemMedicaoMaxVolPendente} trackIdMedindo={TrackIdMedicaoMaxVolPendente?.ToString() ?? "null"} fimNaturalFlag={_fimNaturalDetectado}");
                if (TemMedicaoMaxVolPendente && (_fimNaturalDetectado || DetectarFimNaturalPorPosicao(null)))
                    PersistirMedicaoMaxVolPendenteSeFimNatural("PlayAutomatico");
                else
                    DescartarMedicaoMaxVolAtual("NovaFaixa");
            }
            NotificarStatusVolume(null);
            System.Diagnostics.Debug.WriteLine($"[NORM/MAXVOL] Play entrou index={index} playlist={CurrentPlaylistId}");

            if (_playlist == null || _playlist.Count == 0)
            {
                GravarLog("[PLAY] Ignorado: playlist vazia ou nula.");
                System.Diagnostics.Debug.WriteLine("[NORM/MAXVOL] Play abortado: playlist vazia ou nula");
                return false;
            }

            if (!retomadaContexto && isUserInitiated)
            {
                CancelarRetornoProgramacao();
                _userOverriddenProgrammedPlaylist = true;
                GravarLog("[PLAYER] Usuário iniciou playback. Programação automática temporariamente desativada.");
            }

            int indiceTocavel;
            Track track;
            string motivo;
            if (retomadaContexto)
            {
                indiceTocavel = index;
                track = _playlist[index];
                motivo = string.Empty;
                if (track == null || string.IsNullOrWhiteSpace(track.FilePath) || !File.Exists(track.FilePath))
                {
                    GravarLog($"[CONTEXTO] Retomada abortada: faixa invalida index={index}.");
                    return false;
                }
            }
            else if (exigirFaixaExata)
            {
                indiceTocavel = index;
                track = index >= 0 && index < _playlist.Count ? _playlist[index] : null;
                if (track == null || string.IsNullOrWhiteSpace(track.FilePath) || !File.Exists(track.FilePath))
                {
                    motivo = "A faixa selecionada não está disponível no caminho cadastrado.";
                    _ultimoErroInicioReproducao = motivo;
                    GravarLog($"[INDEX-SYNC] Origem=DoubleClick TrackId={track?.Id.ToString() ?? "null"} Motivo=FaixaExataIndisponivel");
                    return false;
                }
            }
            else if (!TryEncontrarFaixaTocavel(index, ignorarBloqueio24Horas, out indiceTocavel, out track, out motivo))
            {
                GravarLog(motivo);
                System.Diagnostics.Debug.WriteLine($"[NORM/MAXVOL] Play abortado: {motivo}");
                Stop();
                NotificarPlaybackError(CurrentTrack, motivo);
                return false;
            }

            if (MaxVolEhInvalidoOuLegado(track.MaxVol))
                track.MaxVol = null;

            GravarLog($"[PLAY] Faixa selecionada indexReal={indiceTocavel}; ID={track.Id}; Titulo={track.Title}; Arquivo={track.FilePath}");
            GravarLog($"[PLAY/PERSIST] START caminho=Play index={indiceTocavel} trackId={track.Id} nome={track.Title} playlistId={CurrentPlaylistId}");
            System.Diagnostics.Debug.WriteLine($"[NORM/MAXVOL] CurrentTrack id={track.Id} titulo={track.Title} MaxVol={(track.MaxVol.HasValue ? track.MaxVol.Value.ToString("0.###") : "null")}");

            if (!retomadaContexto)
            {
                GravarLog($"[PULAR FLOW] PlayCore trackId={track.Id} pularJaResolvido={pularPuladoJaProcessado}");
                bool bloqueiaPorPular = !isUserInitiated
                    && AplicarRegraPularPulado
                    && !pularPuladoJaProcessado
                    && track.Pular > 0
                    && track.Pulado < track.Pular;
                GravarLog($"[PULAR] Play origem={(isUserInitiated ? "manual" : "automatico")}; id={track.Id}; pular={track.Pular}; pulado={track.Pulado}; bloqueia={bloqueiaPorPular}");

                if (bloqueiaPorPular)
                {
                    int puladoAntes = track.Pulado;
                    int novoPulado = _trackRepo.IncrementarPulado(track.Id);
                    AtualizarPuladoEmMemoria(track.Id, novoPulado);
                    GravarLog($"[PULAR] BLOQUEADO ANTES DE TOCAR id={track.Id}; titulo={track.Title}; pular={track.Pular}; puladoAntes={puladoAntes}; puladoDepois={novoPulado}; origem=automatico");
                    TocarProximaFaixaValida(indiceTocavel + 1);
                    return false;
                }

                if (!isUserInitiated)
                {
                    GravarLog($"[PULAR] VAI TOCAR id={track.Id} titulo={track.Title} pular={track.Pular} pulado={track.Pulado} aplicar={AplicarRegraPularPulado} origem=automatico");
                }
                else
                {
                    GravarLog($"[PULAR] VAI TOCAR id={track.Id} titulo={track.Title} pular={track.Pular} pulado={track.Pulado} aplicar={AplicarRegraPularPulado} origem=manual");
                }

                Stop();
            }

            _currentIndex = indiceTocavel;
            if (!retomadaContexto)
            {
                _historicoRegistradoNestaReproducao = false;
                _trackIdHistoricoReproducaoAtual = track.Id;
                _playlistIdHistoricoReproducaoAtual = !TemporaryPlaybackContext && CurrentPlaylistId > 0
                    ? (int?)CurrentPlaylistId
                    : null;
                GravarLog($"[HISTORICO FLOW] PLAY_START trackId={track.Id} listaHistorico={(_playlistIdHistoricoReproducaoAtual.HasValue ? _playlistIdHistoricoReproducaoAtual.Value.ToString() : "NULL")}");
            }

            GravarLog($"Iniciando Play (WaveOut + AutoCue): {track.Title}");

            try
            {
                // 1. Leitor
                var reader = new MediaFoundationReader(track.FilePath);
                _audioFile = reader;
                LogService.GravarEventoDiagnostico($"[AE-REPRODUCAO] Evento=CarregamentoAudio TrackId={track.Id} Geracao={_playbackGeneration + 1} DuracaoMs={reader.TotalTime.TotalMilliseconds:0} PosicaoInicialMs={reader.CurrentTime.TotalMilliseconds:0}");

                // --- 2. LÓGICA DO AUTO-CUE ---
                bool deveExecutarAutoCue = !retomadaContexto && !MusicaJaTemCueDefinido(track);
                if (deveExecutarAutoCue)
                {
                    NotificarStatusCue("Analisando Silêncio...");
                    GravarLog($"[AUTO-CUE] Analisando silêncio para: {track.Title}");

                    track.CutIni = _silenceDetector.AnalisarCutIni(track.FilePath);

                    Task.Run(() =>
                    {
                        try
                        {
                            track.CutFim = _silenceDetector.AnalisarCutFim(track.FilePath);
                            _trackRepo.AtualizarCortesMusica(track.Id, track.CutIni, track.CutFim);

                            string feedback = $"Auto-Cue: Início {track.CutIni}s | Fim {track.CutFim}s";
                            NotificarStatusCue(feedback);
                            GravarLog($"[AUTO-CUE] " + feedback);
                        }
                        catch (Exception exTask)
                        {
                            NotificarStatusCue("Erro na análise de fim.");
                            GravarLog($"[AUTO-CUE_ERRO] {exTask.Message}");
                        }
                    });
                }
                else
                {
                    NotificarStatusCue(null);
                }

                // Aplicação do Corte Inicial
                if (retomadaContexto)
                {
                    TimeSpan posicaoSegura = position < TimeSpan.Zero ? TimeSpan.Zero : position;
                    if (_audioFile.TotalTime > TimeSpan.Zero && posicaoSegura >= _audioFile.TotalTime)
                        posicaoSegura = TimeSpan.Zero;

                    _audioFile.CurrentTime = posicaoSegura;
                    GravarLog($"[CONTEXTO] Posicao retomada requestedMs={position.TotalMilliseconds:0} finalMs={posicaoSegura.TotalMilliseconds:0}.");
                }
                else if (!iniciarNoInicioAbsoluto && track.CutIni > 0)
                {
                    _audioFile.CurrentTime = TimeSpan.FromSeconds(track.CutIni);
                    GravarLog($"[AUDIO] Saltando para {track.CutIni}s");
                }
                // ---------------------------------

                var sampleProvider = reader.ToSampleProvider();
                _equalizerProvider = new EqualizerSampleProvider(sampleProvider, ObterBandasDaTrack(track));

                // 3. Aggregator
                _aggregator = new SampleAggregator(_equalizerProvider, 256);
                System.Diagnostics.Debug.WriteLine("[NORM/MAXVOL] SampleAggregator criado");
                _aggregator.FftCalculated += (s, args) => NotificarFft(args.Result);
                _aggregator.WaveformDataReceived += data => NotificarWaveform(data);
                _aggregator.StereoWaveformDataReceived += data => NotificarStereoWaveform(data);
                if (!_stereoVisualLogEmitido)
                {
                    _stereoVisualLogEmitido = true;
                    System.Diagnostics.Debug.WriteLine($"[VISUAL/STEREO] channels={_aggregator.WaveFormat.Channels} modo={(_aggregator.WaveFormat.Channels > 1 ? "Stereo" : "Mono")}");
                }
                _aggregator.PeakMeasured += Aggregator_PeakMeasured;

                IniciarMedicaoMaxVolAtual(track);
                if (retomadaContexto)
                    GravarLog($"[CONTEXTO] Medicao MaxVol reiniciada para trackId={track.Id}; nenhuma medicao parcial foi persistida.");

                // 4. Volume e Proteção do Visual Studio
                _volumeProvider = new VolumeSampleProvider(_aggregator);

                AtualizarFatorNormalizacaoAtual(track);

                // 5. O pulo do gato para drivers genéricos (Retorno para 16-bit)
                var finalWaveProvider = new SampleToWaveProvider16(_volumeProvider);

                // 6. Seleção Dinâmica do Dispositivo (A sua inteligência do Git)
                int deviceId = ObterIndiceDispositivoWaveOut();

                // 7. Inicialização WaveOutEvent
                _waveOut = new WaveOutEvent();
                _waveOut.DeviceNumber = deviceId;
                _waveOut.DesiredLatency = 200;
                _waveOut.NumberOfBuffers = 2;

                _waveOut.Init(finalWaveProvider);
                GravarLog("WaveOut Init OK.");

                _trackIdDaExecucaoCarregada = track.Id;
                _playbackGeneration++;
                int trackIdExecucao = track.Id;
                long geracaoExecucao = _playbackGeneration;
                _playbackStoppedHandler = (sender, args) => OnPlaybackStopped(sender, args, trackIdExecucao, geracaoExecucao);
                _waveOut.PlaybackStopped += _playbackStoppedHandler;
                _waveOut.Play();
                LogService.GravarEventoDiagnostico($"[AE-REPRODUCAO] Evento=PlayIniciado TrackId={track.Id} Geracao={geracaoExecucao} PosicaoMs={_audioFile.CurrentTime.TotalMilliseconds:0} DuracaoMs={_audioFile.TotalTime.TotalMilliseconds:0}");
                if (!shouldPlay)
                    _waveOut.Pause();
                GravarLog("Playback Iniciado.");
                GravarLog($"[PLAY/PERSIST] WAVE_PLAY_OK trackId={track.Id}");
                if (!retomadaContexto)
                {
                    RegistrarInicioReproducao(track, "Play");
                    GravarLog("[HISTORICO] Removida gravacao no inicio do playback");
                    NotificarTrackChanged(track);
                    GravarLog($"[PLAY] TrackChanged notificado: ID={track.Id}; Posicao={_audioFile?.CurrentTime}; Total={_audioFile?.TotalTime}");
                }
                else
                {
                    AssociarExecucaoLogExistente(track);
                    GravarLog($"[CONTEXTO] Retomada preparada trackId={track.Id}; tocando={shouldPlay}; TrackChanged suprimido.");
                }

                return true;
            }
            catch (Exception ex)
            {
                _ultimoErroInicioReproducao = ex.Message;
                GravarLog($"ERRO FATAL: {ex.Message}\n{ex.StackTrace}");
                RegistrarLogErro(track, ex);

                if (!retomadaContexto && !isUserInitiated && ArquivoNaoEncontrado(ex))
                {
                    GravarLog($"[AUDIO] Faixa ausente ao abrir. Pulando para a próxima valida.");
                    TocarProximaFaixaValida(_currentIndex + 1);
                    return false;
                }

                if (!exigirFaixaExata)
                    NotificarPlaybackError(track, $"Erro: {ex.Message}");
                return false;
            }
        }

        public void TogglePlayPause()
        {
            if (_waveOut == null) { if (_playlist.Count > 0) Play(0); return; }
            if (_waveOut.PlaybackState == PlaybackState.Playing) _waveOut.Pause();
            else _waveOut.Play();
        }

        public void Stop()
        {
            try
            {
                DescartarMedicaoMaxVolAtual("Stop");
                GravarLog($"[STOP] Solicitado; waveOutState={_waveOut?.PlaybackState.ToString() ?? "null"}; audioFile={_audioFile?.GetType().Name ?? "null"}");
                LogService.GravarEventoDiagnostico($"[AE-REPRODUCAO] Evento=ParadaAudio TrackId={CurrentPlaybackTrackId?.ToString() ?? "null"} Geracao={_playbackGeneration} PosicaoMs={CurrentTime.TotalMilliseconds:0} DuracaoMs={TotalTime.TotalMilliseconds:0} Origem=Stop Motivo=SOLICITADO");
                if (_waveOut != null)
                {
                    if (_playbackStoppedHandler != null)
                        _waveOut.PlaybackStopped -= _playbackStoppedHandler;
                    _waveOut.Stop();
                    _waveOut.Dispose();
                    _waveOut = null;
                    _playbackStoppedHandler = null;
                }
                if (_audioFile != null)
                {
                    _audioFile.Dispose();
                    _audioFile = null;
                }
                _equalizerProvider = null;
                _volumeProvider = null;
                GravarLog("[STOP] Concluido.");
            }
            catch (Exception ex)
            {
                GravarLog($"Erro ao parar: {ex.Message}");
            }
        }

        public void PreviewEqualizerBands(int[] bandValues, bool ativa)
        {
            _equalizerProvider?.UpdateBands(ativa ? bandValues : EqualizerPreset.CreateFlatBands());
        }

        public void RestaurarEqualizacaoDaTrackAtual()
        {
            if (CurrentTrack == null)
            {
                return;
            }

            _equalizerProvider?.UpdateBands(ObterBandasDaTrack(CurrentTrack));
        }

        public void AplicarEqualizacaoDaTrack(Track track)
        {
            if (track == null || CurrentTrack == null || track.Id != CurrentTrack.Id)
            {
                return;
            }

            _equalizerProvider?.UpdateBands(ObterBandasDaTrack(track));
        }

        public void Next()
        {
            AvancarParaProximaFaixa(false);
        }

        public void NextAutomatico()
        {
            AvancarParaProximaFaixa(true);
        }

        private void AvancarParaProximaFaixa(bool automatico)
        {
            GravarLog($"[NEXT] Solicitado automatico={automatico}; playlistCount={_playlist?.Count ?? 0}; currentIndex={_currentIndex}; waveOutState={_waveOut?.PlaybackState.ToString() ?? "null"}");
            if (_playlist == null || _playlist.Count == 0)
            {
                GravarLog("[NEXT] Ignorado: playlist vazia ou nula.");
                return;
            }
            if (!_fimNaturalDetectado) DescartarMedicaoMaxVolAtual("Next");
            _isNextCallInitiated = true;
            _manualNextRequested = !automatico;

            if (_waveOut != null)
            {
                _waveOut.Stop();
                return;
            }

            if (automatico)
                TocarProximaFaixaValida(_currentIndex + 1);
            else
                Play(_currentIndex + 1, false, true, true);

            // Sem WaveOut nao havera callback para limpar estas marcas.
            _isNextCallInitiated = false;
            _manualNextRequested = false;
        }

        // METODO: OnPlaybackStopped
        // VERSÃO: 2.0
        // MOTIVO: Intercepta o fim da faixa para verificar se há uma troca de playlist agendada antes de tocar a próxima música.
        private bool DetectarFimNaturalPorPosicao(StoppedEventArgs stoppedArgs)
        {
            if (stoppedArgs != null && stoppedArgs.Exception != null) return false;
            if (_isNextCallInitiated || _audioFile == null || CurrentTrack == null) return false;
            TimeSpan fimPrevisto = CurrentTrack.CutFim > 0 ? TimeSpan.FromSeconds(CurrentTrack.CutFim) : _audioFile.TotalTime;
            return fimPrevisto > TimeSpan.Zero && _audioFile.CurrentTime >= fimPrevisto - TimeSpan.FromSeconds(2d);
        }

        private void OnPlaybackStopped(object sender, StoppedEventArgs e, int eventTrackId, long eventGeneration)
        {
            try
            {
                if (!ReferenceEquals(sender, _waveOut)
                    || eventGeneration != _playbackGeneration
                    || _trackIdDaExecucaoCarregada != eventTrackId)
                {
                    LogService.GravarEventoDiagnostico($"[AE-REPRODUCAO] Evento=CallbackIgnorado TrackId={eventTrackId} Geracao={eventGeneration} Motivo=GERACAO_ANTIGA TrackIdAtual={_trackIdDaExecucaoCarregada?.ToString() ?? "null"} GeracaoAtual={_playbackGeneration} InstanciaAtual={ReferenceEquals(sender, _waveOut)}");
                    return;
                }

                LogService.GravarEventoDiagnostico($"[AE-REPRODUCAO] Evento=PlaybackStopped TrackId={eventTrackId} Geracao={eventGeneration} PosicaoMs={CurrentTime.TotalMilliseconds:0} DuracaoMs={TotalTime.TotalMilliseconds:0} PlaybackState={_waveOut?.PlaybackState.ToString() ?? "null"} Excecao={e.Exception?.GetType().Name ?? "nenhuma"}");
                if (_suspensaoDeContextoEmAndamento)
                {
                    GravarLog("[CONTEXTO] PlaybackStopped ignorado durante suspensao tecnica.");
                    return;
                }

                bool fimNaturalFlag = _fimNaturalDetectado && e.Exception == null;
                bool fimNaturalPosicao = DetectarFimNaturalPorPosicao(e);
                bool fimNaturalFinal = fimNaturalFlag || fimNaturalPosicao;
                RegistrarHistoricoSeFimNatural(CurrentTrack, fimNaturalFinal, "OnPlaybackStopped");
                GravarLog($"[AUDIO/MAXVOL FLOW] STOPPED_ENTER currentTrackId={CurrentTrack?.Id.ToString() ?? "null"} trackIdMedindo={_trackIdMedindoMaxVol?.ToString() ?? "null"} medindo={_medindoMaxVolAtual} maxMedido={_maxVolMedidoAtual:0.###} fimNaturalFlag={fimNaturalFlag} fimNaturalPosicao={fimNaturalPosicao} fimNaturalFinal={fimNaturalFinal} vaiTrocarLista={_isNextCallInitiated}");
                GravarLog($"[NORM/MAXVOL] OnPlaybackStopped fimNaturalFlag={fimNaturalFlag} fimNaturalPosicao={fimNaturalPosicao} fimNaturalFinal={fimNaturalFinal} isStopping={_isNextCallInitiated} exception={(e.Exception == null ? "null" : e.Exception.Message)}");
                if (fimNaturalFinal) GravarMedicaoMaxVolAtualSeFimNatural();
                else DescartarMedicaoMaxVolAtual("PlaybackStopped nao natural");
                _fimNaturalDetectado = false;
                GravarLog($"[STOPPED] Entrou; handling={_handlingPlaybackStopped}; next={_isNextCallInitiated}; currentIndex={_currentIndex}; exception={e.Exception?.Message ?? "null"}");

                if (_handlingPlaybackStopped)
                {
                    GravarLog("Ignorando PlaybackStopped reentrante.");
                    return;
                }

                _handlingPlaybackStopped = true;

                if (e.Exception != null)
                {
                    GravarLog($"Parada com erro: {e.Exception.Message}");
                    NotificarPlaybackError(CurrentTrack, $"Erro no audio: {e.Exception.Message}");
                    _handlingPlaybackStopped = false;
                    return;
                }

                var faixaFinalizada = CurrentTrack;
                bool finishedNaturally = false;

                if (faixaFinalizada != null && _audioFile != null)
                {
                    TimeSpan intendedEndTime = faixaFinalizada.CutFim > 0
                        ? TimeSpan.FromSeconds(faixaFinalizada.CutFim)
                        : _audioFile.TotalTime;

                    bool terminouNoPontoEsperado = Math.Abs((_audioFile.CurrentTime - intendedEndTime).TotalSeconds) <= 1;
                    bool fimNaturalDeCorteAutomatico = faixaFinalizada.CutFim > 0
                        && terminouNoPontoEsperado
                        && _isNextCallInitiated
                        && !_manualNextRequested;
                    finishedNaturally = e.Exception == null && (fimNaturalFinal || fimNaturalDeCorteAutomatico);
                    GravarLog($"[STOPPED] Faixa={faixaFinalizada.Id}; atual={_audioFile.CurrentTime}; fimPrevisto={intendedEndTime}; natural={finishedNaturally}; naturalDetectado={fimNaturalFinal}; corteAutomatico={fimNaturalDeCorteAutomatico}; next={_isNextCallInitiated}; manualNext={_manualNextRequested}");

                    if (finishedNaturally)
                    {
                        NotificarTrackFinishedNaturally(faixaFinalizada);
                    }
                }

                if (finishedNaturally && _trocaPlaylistAposFimNaturalPendente.HasValue)
                {
                    int playlistIdPendente = _trocaPlaylistAposFimNaturalPendente.Value;
                    _trocaPlaylistAposFimNaturalPendente = null;
                    GravarLog("[SCAN] fim natural consumiu retorno para playlist " + playlistIdPendente + ".");
                    NotificarTrocaPlaylist(playlistIdPendente);
                    _handlingPlaybackStopped = false;
                    return;
                }

                if (finishedNaturally && _retornoProgramacaoPendente)
                {
                    _retornoProgramacaoPendente = false;
                    var programacoesRetorno = _progRepo.ListarProgramacao();
                    int? listaRetorno = _progService.SugerirPlaylistPorHorario(programacoesRetorno);
                    if (listaRetorno.HasValue)
                    {
                        _userOverriddenProgrammedPlaylist = false;
                        _lastKnownScheduledPlaylistId = listaRetorno.Value;
                        GravarLog($"[PROGRAMACAO] retorno efetivado lista={listaRetorno.Value}");
                        NotificarTrocaPlaylist(listaRetorno.Value);
                        _handlingPlaybackStopped = false;
                        return;
                    }

                    GravarLog("[PROGRAMACAO] retorno sem lista valida; seguindo comportamento atual");
                }

                // GATILHO DA PROGRAMAÇÃO (Requisito 2.1)
                if (finishedNaturally && ListaAtualEhAEscolher() && !ExisteProximaFaixaValidaSemWrap())
                {
                    int? idPlaylistProgramadaAEscolher = _programacaoAtiva
                        ? ObterPlaylistProgramadaAtual()
                        : null;
                    if (idPlaylistProgramadaAEscolher.HasValue && ListaAtualEhAEscolher(idPlaylistProgramadaAEscolher.Value))
                        idPlaylistProgramadaAEscolher = null;

                    if (idPlaylistProgramadaAEscolher.HasValue && idPlaylistProgramadaAEscolher.Value != CurrentPlaylistId)
                    {
                        GravarLog($"[AESCOLHER] Fim natural detectado. Carregando lista programada {idPlaylistProgramadaAEscolher.Value} mesmo com programação {(_programacaoAtiva ? "LIGADA" : "DESLIGADA")}.");
                        GravarLog($"[AE-FIM-NATURAL] Evento=Avanco ExisteProximaElegivel=False Motivo=FimSequencia TrackId={faixaFinalizada?.Id.ToString() ?? "null"}");
                        GravarLog($"[AE-RETORNO-PROGRAMACAO] Evento=Decisao ProgramacaoAtiva={_programacaoAtiva} PlaylistProgramadaAgora={idPlaylistProgramadaAEscolher.Value} PlaylistOrigem={CurrentPlaylistId}");
                        bool retornoSolicitado = NotificarRetornoNormalAposFimNatural(idPlaylistProgramadaAEscolher.Value);
                        _handlingPlaybackStopped = false;
                        if (!retornoSolicitado)
                            GravarLog("[AE-RETORNO-PROGRAMACAO] Evento=Falha Etapa=Solicitacao Motivo=EventoSemAssinante");
                        return;
                    }

                    GravarLog($"[AE-FIM-NATURAL] Evento=Avanco ExisteProximaElegivel=False Motivo=FimSequencia TrackId={faixaFinalizada?.Id.ToString() ?? "null"}");
                    GravarLog($"[AE-RETORNO-PROGRAMACAO] Evento=Decisao ProgramacaoAtiva={_programacaoAtiva} PlaylistProgramadaAgora=null PlaylistOrigem={CurrentPlaylistId}");
                    bool retornoSolicitadoSemProgramacao = NotificarRetornoNormalAposFimNatural(null);
                    _handlingPlaybackStopped = false;
                    if (!retornoSolicitadoSemProgramacao)
                    {
                        string motivoSemDestino = _playlist == null || _playlist.Count == 0
                            ? "AEscolher ficou sem músicas e não há playlist normal programada para continuar."
                            : "Não há próxima faixa elegível na AEscolher nem playlist normal programada.";
                        GravarLog($"[AE-RETORNO-PROGRAMACAO] Evento=Falha Etapa=Destino Motivo={motivoSemDestino}");
                        NotificarPlaybackError(null, motivoSemDestino);
                    }
                    return;
                }

                if (_programacaoAtiva && !ListaAtualEhAEscolher())
                {
                    var todasProgramacoes = _progRepo.ListarProgramacao();
                    int? idPlaylistProgramada = _progService.SugerirPlaylistPorHorario(todasProgramacoes);

           // Lógica para resetar override do usuário e atualizar o último ID de playlist agendada conhecida
                    if (idPlaylistProgramada.HasValue)
                    {
                        if (!_lastKnownScheduledPlaylistId.HasValue || idPlaylistProgramada.Value != _lastKnownScheduledPlaylistId.Value)
                        {
                            _userOverriddenProgrammedPlaylist = false; // A playlist agendada mudou, resetar override
                            _lastKnownScheduledPlaylistId = idPlaylistProgramada.Value;
                            GravarLog($"[AGENDADOR] Playlist agendada mudou para {idPlaylistProgramada.Value}. Override de usuário resetado.");
                        }
                    }
                    else // Não há playlist programada para o horário atual
                    {
                        if (_lastKnownScheduledPlaylistId.HasValue) // Se havia uma playlist programada antes, mas agora não há
                        {
                            _userOverriddenProgrammedPlaylist = false; // Resetar override
                            _lastKnownScheduledPlaylistId = null; // Limpar o último ID de playlist agendada conhecida
                            GravarLog($"[AGENDADOR] Nenhuma playlist programada detectada. Override de usuário resetado.");
                        }
                    }

                    // Lógica para decidir se deve haver uma troca programada
                    if (idPlaylistProgramada.HasValue && !_userOverriddenProgrammedPlaylist)
                    {
                        // Existe uma playlist programada e o usuário NÃO a sobrepôs (ou a sobreposição foi resetada)
                        // Agora, verificamos se a playlist programada é diferente da que está tocando no momento
                        if (idPlaylistProgramada.Value != CurrentPlaylistId)
                        {
                            GravarLog($"[AGENDADOR] Mudança programada detectada: Saindo de {CurrentPlaylistId} para {idPlaylistProgramada.Value}");
                            NotificarTrocaPlaylist(idPlaylistProgramada.Value);
                            _handlingPlaybackStopped = false;
                            return; // Sai após agendar a troca
                        }
                        else
                        {
                            GravarLog($"[AGENDADOR] Playlist programada já é a atual ({CurrentPlaylistId}). Nenhuma ação necessária.");
                        }
                    }
                    else if (_userOverriddenProgrammedPlaylist)
                    {
                        // Existe uma playlist programada, mas o usuário a sobrepôs manualmente.
                        // A programação será ignorada até que um novo bloco programado inicie.
                        GravarLog($"[AGENDADOR] Mudança programada ignorada. Usuário sobrepôs a programação.");
                    }
                    // Se idPlaylistProgramada.HasValue é false, não há playlist programada para o horário, então nenhuma ação é necessária aqui.
                    // O fluxo continua para TocarProximaFaixaValida.
                }

                // Fluxo normal caso não haja troca agendada ou override
                // Substituir o if/else por TocarProximaFaixaValida para manter isUserInitiated=false
                TocarProximaFaixaValidaComSeguranca(_currentIndex + 1, _manualNextRequested);
            }
            catch (Exception ex)
            {
                GravarLog($"Erro em OnPlaybackStopped: {ex.Message}\n{ex.StackTrace}");
                NotificarPlaybackError(CurrentTrack, $"Erro ao trocar musica: {ex.Message}");
                _handlingPlaybackStopped = false;
            }
            finally
            {
                _isNextCallInitiated = false;
                _manualNextRequested = false;
                GravarLog("[STOPPED] Saiu do callback.");
            }
        }

        private void TocarProximaFaixaValidaComSeguranca(int indiceInicial, bool manual = false)
        {
            Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(120).ConfigureAwait(false);
                    GravarLog($"[NEXT_SAFE] Iniciando proxima a partir do indice {indiceInicial}; manual={manual}.");
                    if (manual)
                        Play(indiceInicial, false, true, true);
                    else
                        TocarProximaFaixaValida(indiceInicial);
                }
                catch (Exception ex)
                {
                    GravarLog($"Erro ao iniciar proxima faixa com seguranca: {ex.Message}\n{ex.StackTrace}");
                    NotificarPlaybackError(CurrentTrack, $"Erro ao iniciar proxima musica: {ex.Message}");
                }
                finally
                {
                    _handlingPlaybackStopped = false;
                }
            });
        }

        private bool ExisteProximaFaixaValidaSemWrap()
        {
            if (_playlist == null || _playlist.Count == 0)
                return false;

            int inicio = _currentIndex + 1;
            if (inicio < 0)
                inicio = 0;

            for (int i = inicio; i < _playlist.Count; i++)
            {
                var track = _playlist[i];
                if (track == null || string.IsNullOrWhiteSpace(track.FilePath) || !File.Exists(track.FilePath))
                    continue;

                if (track.LastPlayedAt.HasValue && track.LastPlayedAt.Value > DateTime.Now.AddHours(-24))
                    continue;

                if (DevePularPorPularPulado(track))
                    continue;

                if (track.Pular > 0 && track.Pulado >= track.Pular)
                    continue;

                return true;
            }

            return false;
        }

        public void Dispose() => Stop();
        public void AtualizarIndiceAposRemocao(int novoIndice) => this._currentIndex = novoIndice;

        private int[] ObterBandasDaTrack(Track track)
        {
            if (track != null && track.EqualizacaoAtiva)
            {
                if (track.EqualizacaoBandas != null && track.EqualizacaoBandas.Any(v => v != 0))
                {
                    return track.EqualizacaoBandas;
                }

                if (track.EqualizacaoPresetId > 0)
                {
                    var presetMusica = _trackRepo.ObterPresetEqualizacao(track.EqualizacaoPresetId);
                    if (presetMusica != null)
                    {
                        return presetMusica.ToBands();
                    }
                }
            }

            if (!EqualizacaoGeralStore.Ativa)
            {
                return EqualizerPreset.CreateFlatBands();
            }

            if (EqualizacaoGeralStore.Bandas != null && EqualizacaoGeralStore.Bandas.Length == EqualizerPreset.BandCount)
            {
                return EqualizacaoGeralStore.Bandas;
            }

            return EqualizerPreset.CreateFlatBands();
        }

        private void RegistrarLogErro(Track track, Exception ex)
        {
            try
            {
                string arquivoLog = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Log_Erros_Playback.txt");
                File.AppendAllText(arquivoLog, $"{DateTime.Now} - {track?.Title ?? "Sem faixa"} - {ex.Message}\n{ex.StackTrace}\n");
            }
            catch { }
        }

        private bool TryEncontrarFaixaTocavel(int indiceInicial, bool ignorarBloqueio24Horas, out int indiceTocavel, out Track track, out string motivo)
        {
            indiceTocavel = -1;
            track = null;
            motivo = string.Empty;
            GravarLog($"[BUSCA] Procurando faixa tocavel a partir de {indiceInicial}; ignorar24h={ignorarBloqueio24Horas}");

            if (_playlist == null || _playlist.Count == 0)
            {
                motivo = "[AUDIO] Playlist vazia.";
                return false;
            }

            int total = _playlist.Count;
            if (!RepeatPlaylistAtEnd && indiceInicial >= total)
            {
                GravarLog("[NEXT] Fim da lista temporária; repetição desativada.");
                Stop();
                return false;
            }
            int inicio = indiceInicial < 0 ? 0 : indiceInicial % total;

            for (int i = 0; i < total; i++)
            {
                int candidato = (inicio + i) % total;
                var faixa = _playlist[candidato];
                if (faixa == null)
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(faixa.FilePath))
                {
                    GravarLog($"[AUDIO] Faixa sem caminho ignorada: {faixa.Title ?? $"#{candidato}"}");
                    continue;
                }

                if (!File.Exists(faixa.FilePath))
                {
                    GravarLog($"[AUDIO] Arquivo ausente ignorado: {faixa.FilePath}");
                    continue;
                }

                if (!ignorarBloqueio24Horas && faixa.LastPlayedAt.HasValue && faixa.LastPlayedAt.Value > DateTime.Now.AddHours(-24))
                {
                    GravarLog($"[AUDIO] Faixa tocada ha menos de 24h ignorada: {faixa.Title}");
                    continue;
                }

                indiceTocavel = candidato;
                track = faixa;
                GravarLog($"[BUSCA] Faixa aceita index={candidato}; ID={faixa.Id}; Titulo={faixa.Title}");
                return true;
            }

            motivo = "[AUDIO] Nenhuma faixa válida encontrada na playlist.";
            return false;
        }

        private void TocarProximaFaixaValida(int indiceInicial)
        {
            if (_playlist == null || _playlist.Count == 0)
            {
                GravarLog("[NEXT] Ignorado: playlist vazia ou nula.");
                Stop();
                return;
            }

            int total = _playlist.Count;
            if (!RepeatPlaylistAtEnd && indiceInicial >= total)
            {
                GravarLog("[NEXT] Fim da lista temporária; repetição desativada.");
                Stop();
                return;
            }
            int inicio = indiceInicial < 0 ? 0 : indiceInicial % total;
            GravarLog($"[PULAR FLOW] Inicio busca startIndex={indiceInicial} count={total} aplicar={AplicarRegraPularPulado}");

            if (!AplicarRegraPularPulado)
            {
                GravarLog($"[PULAR FLOW] Escolhida index={inicio} trackId={_playlist[inicio]?.Id.ToString() ?? "null"}");
                Play(inicio, false, false, true);
                return;
            }

            // No maximo duas passadas: a primeira atualiza Pulado; a segunda
            // encontra a faixa que acabou de atingir o limite e a libera.
            for (int passada = 0; passada < 2; passada++)
            {
                for (int tentativa = 0; tentativa < total; tentativa++)
                {
                    int candidato = (inicio + tentativa) % total;
                    Track track = _playlist[candidato];
                    if (track == null || string.IsNullOrWhiteSpace(track.FilePath) || !File.Exists(track.FilePath))
                        continue;

                    GravarLog($"[PULAR FLOW] Avaliar index={candidato} trackId={track.Id} pular={track.Pular} pulado={track.Pulado}");

                    if (DevePularPorPularPulado(track))
                    {
                        int puladoAntes = track.Pulado;
                        int novoPulado = _trackRepo.IncrementarPulado(track.Id);
                        AtualizarPuladoEmMemoria(track.Id, novoPulado);
                        GravarLog($"[PULAR FLOW] Skip trackId={track.Id} puladoAntes={puladoAntes} puladoDepois={novoPulado}");
                        continue;
                    }

                    if (track.Pular > 0 && track.Pulado >= track.Pular)
                    {
                        int novoPulado = _trackRepo.ResetarPulado(track.Id);
                        AtualizarPuladoEmMemoria(track.Id, novoPulado);
                        GravarLog($"[PULAR FLOW] Liberada trackId={track.Id} motivo=PuladoAtingiuPular puladoResetado={novoPulado}");
                    }

                    GravarLog($"[PULAR FLOW] Escolhida index={candidato} trackId={track.Id}");
                    // A regra foi resolvida nesta varredura. PlayCore nao pode
                    // reavaliar a mesma faixa e reiniciar a busca.
                    Play(candidato, false, false, true);
                    return;
                }
            }

            GravarLog("[PULAR FLOW] Nenhuma tocavel apos varredura");
            Stop();
            NotificarPlaybackError(CurrentTrack, "[AUDIO] Nenhuma faixa elegível encontrada na playlist.");
        }

        private bool DevePularPorPularPulado(Track track)
        {
            return track != null && track.Pular > 0 && track.Pulado < track.Pular;
        }

        private void AtualizarPuladoEmMemoria(int trackId, int novoPulado)
        {
            if (_playlist == null) return;

            foreach (var item in _playlist.Where(t => t != null && t.Id == trackId))
            {
                item.Pulado = novoPulado;
                System.Diagnostics.Debug.WriteLine($"[PERSIST] AtualizouMemoriaPulado trackId={trackId} valor={novoPulado}");
            }
        }

        private void IniciarMedicaoMaxVolAtual(Track track)
        {
            if (!MusicaPrecisaMedirMaxVol(track))
            {
                _medindoMaxVolAtual = false;
                _maxVolMedidoAtual = 0d;
                _trackIdMedindoMaxVol = null;
                _ultimaNotificacaoMaxVol = DateTime.MinValue;
                System.Diagnostics.Debug.WriteLine($"[NORM/MAXVOL] MedicaoLigada=False motivo={(track == null ? "TrackNull" : $"MaxVolJaExiste valor={track.MaxVol.Value:0.###}")}");
                return;
            }

            if (MaxVolEhInvalidoOuLegado(track.MaxVol))
                track.MaxVol = null;

            _medindoMaxVolAtual = true;
            _maxVolMedidoAtual = 0d;
            _trackIdMedindoMaxVol = track.Id;
            _ultimaNotificacaoMaxVol = DateTime.MinValue;
            System.Diagnostics.Debug.WriteLine($"[NORM/MAXVOL] MedicaoLigada=True trackId={track.Id} motivo=MaxVolNullOuInvalido");
        }

        private bool MusicaPrecisaMedirMaxVol(Track track)
        {
            return track != null && (!track.MaxVol.HasValue || MaxVolEhInvalidoOuLegado(track.MaxVol));
        }

        private bool MaxVolEhInvalidoOuLegado(double? maxVol)
        {
            return maxVol.HasValue && maxVol.Value >= MaxVolInvalidLegacyThreshold;
        }

        private void FinalizarMedicaoMaxVolAtual()
        {
            if (!_medindoMaxVolAtual || !_trackIdMedindoMaxVol.HasValue)
                return;

            int trackId = _trackIdMedindoMaxVol.Value;
            double picoMedido = _maxVolMedidoAtual;

            _medindoMaxVolAtual = false;
            _maxVolMedidoAtual = 0d;
            _trackIdMedindoMaxVol = null;

            if (picoMedido <= 0d)
                return;

            System.Diagnostics.Debug.WriteLine($"[NORM/MAXVOL] FinalizarMedicao trackId={trackId} max={picoMedido:0.###}");
            NotificarStatusVolume($"Máximo detectado: {picoMedido.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}");

            var trackEmMemoria = CurrentTrack != null && CurrentTrack.Id == trackId
                ? CurrentTrack
                : (_playlist != null ? _playlist.FirstOrDefault(t => t != null && t.Id == trackId) : null);

            if (trackEmMemoria != null && !trackEmMemoria.MaxVol.HasValue)
            {
                _trackRepo.AtualizarMusicaMaxVolSeNulo(trackId, picoMedido);
                trackEmMemoria.MaxVol = picoMedido;
                TrackMaxVolMeasured?.Invoke(trackId, picoMedido);

                if (CurrentPlaylistId > 0)
                {
                    _trackRepo.RecalcularListaMinMaxVol(CurrentPlaylistId);
                }
            }
        }

        private void DescartarMedicaoMaxVolAtual(string motivo)
        {
            if (!_medindoMaxVolAtual || !_trackIdMedindoMaxVol.HasValue)
                return;

            int trackId = _trackIdMedindoMaxVol.Value;
            double picoMedido = _maxVolMedidoAtual;

            _medindoMaxVolAtual = false;
            _maxVolMedidoAtual = 0d;
            _trackIdMedindoMaxVol = null;
            _ultimaNotificacaoMaxVol = DateTime.MinValue;

            System.Diagnostics.Debug.WriteLine($"[NORM/MAXVOL] Medicao descartada motivo={motivo} trackId={trackId} max={picoMedido:0.###}");
            GravarLog($"[AUDIO/MAXVOL FLOW] DISCARD trackId={trackId} maxMedido={picoMedido:0.###} motivo={motivo}");
        }

        private void GravarMedicaoMaxVolAtualSeFimNatural()
        {
            if (!_medindoMaxVolAtual || !_trackIdMedindoMaxVol.HasValue) return;
            int trackId = _trackIdMedindoMaxVol.Value; double picoMedido = _maxVolMedidoAtual;
            GravarLog($"[NORM/MAXVOL] Fim playback trackIdAtual={CurrentTrack?.Id.ToString() ?? "null"} trackIdMedindo={trackId} medindo={_medindoMaxVolAtual} maxMedido={picoMedido:0.###}");
            _medindoMaxVolAtual = false; _maxVolMedidoAtual = 0d; _trackIdMedindoMaxVol = null; _ultimaNotificacaoMaxVol = DateTime.MinValue;
            if (picoMedido <= 0d || double.IsNaN(picoMedido) || double.IsInfinity(picoMedido) || picoMedido >= MaxVolInvalidLegacyThreshold) return;
            GravarLog($"[AUDIO/MAXVOL FLOW] PERSIST_START trackId={trackId} maxMedido={picoMedido:0.###}");
            double? valorDepois = _trackRepo.AtualizarMusicaMaxVolSeNulo(trackId, picoMedido);
            GravarLog($"[AUDIO/MAXVOL FLOW] PERSIST_RESULT trackId={trackId} valorBanco={(valorDepois.HasValue ? valorDepois.Value.ToString("0.###") : "null")} valido={valorDepois.HasValue}");
            GravarLog($"[NORM/MAXVOL] UPDATE/SELECT_AFTER trackId={trackId} valorDepois={(valorDepois.HasValue ? valorDepois.Value.ToString("0.###") : "null")}");
            if (!valorDepois.HasValue) return;
            if (_playlist != null) foreach (var track in _playlist) if (track != null && track.Id == trackId) track.MaxVol = valorDepois.Value;
            if (CurrentTrack != null && CurrentTrack.Id == trackId) CurrentTrack.MaxVol = valorDepois.Value;
            GravarLog($"[NORM/MAXVOL] EVENT_FIRE TrackMaxVolMeasured trackId={trackId} maxVol={valorDepois.Value:0.###}");
            TrackMaxVolMeasured?.Invoke(trackId, valorDepois.Value);
            if (CurrentPlaylistId > 0) _trackRepo.RecalcularListaMinMaxVol(CurrentPlaylistId);
        }
        private void Aggregator_PeakMeasured(float peak)
        {
            try
            {
                if (!_medindoMaxVolAtual || !_trackIdMedindoMaxVol.HasValue)
                    return;

                if (peak <= 0.000001f)
                    return;

                if (peak <= _maxVolMedidoAtual)
                    return;

                _maxVolMedidoAtual = peak;

                DateTime agora = DateTime.Now;
                if ((agora - _ultimaNotificacaoMaxVol).TotalMilliseconds < 250)
                    return;

                _ultimaNotificacaoMaxVol = agora;
                string mensagem = $"Máximo detectado: {_maxVolMedidoAtual.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}";
                NotificarStatusVolume(mensagem);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[NORM/MAXVOL ERRO] Aggregator_PeakMeasured: {ex}");
            }
        }

        private void AtualizarFatorNormalizacaoAtual(Track track)
        {
            _fatorNormalizacaoAtual = 1.0f;

            double? trackMaxVol = track?.MaxVol;
            if (MaxVolEhInvalidoOuLegado(trackMaxVol))
                trackMaxVol = null;

            double? listaMinMaxVol = null;
            string statusNormalizacao = null;
            string origemNormalizacao = "OFF";

            if (NormalizacaoAtiva && track != null && TentarCalcularFatorNormalizacaoLufs(track, out double fatorLufs,
                out double gainDesejadoDb, out double eqPositiveReserveDb, out double peakHeadroomDb, out double gainAplicadoDb))
            {
                origemNormalizacao = "LUFS";
                _fatorNormalizacaoAtual = (float)fatorLufs;
                DefinirStatusNormalizacaoPorGanho(gainAplicadoDb, ref statusNormalizacao);
                GravarLogLoudnessLufs(track, gainDesejadoDb, eqPositiveReserveDb, peakHeadroomDb, gainAplicadoDb, fatorLufs);
            }
            else if (NormalizacaoAtiva && track != null && trackMaxVol.HasValue && trackMaxVol.Value > 0d && CurrentPlaylistId > 0)
            {
                origemNormalizacao = "MAXVOL";

                try
                {
                    // Etapa 46: referencia = MEDIANA dos MaxVol validos da lista (nivel
                    // tipico), lida sob demanda. Nao usa mais o MIN persistido, que
                    // atenuava quase toda a lista em ~99%.
                    listaMinMaxVol = _trackRepo?.ObterReferenciaNormalizacaoLista(CurrentPlaylistId);
                    if (MaxVolEhInvalidoOuLegado(listaMinMaxVol))
                        listaMinMaxVol = null;

                    if (listaMinMaxVol.HasValue && listaMinMaxVol.Value > 0d && trackMaxVol.Value > listaMinMaxVol.Value)
                    {
                        // Etapa 46: regra conservadora. Atenua somente o que excede a
                        // referencia; faixa no nivel da referencia (ou abaixo) fica em
                        // 1.0 - a normalizacao nunca amplifica.
                        double fator = listaMinMaxVol.Value / trackMaxVol.Value;
                        if (double.IsNaN(fator) || double.IsInfinity(fator) || fator <= 0d)
                            fator = 1.0d;
                        if (fator > 1.0d)
                            fator = 1.0d;

                        _fatorNormalizacaoAtual = (float)fator;
                        int reducao = (int)Math.Round((1.0f - _fatorNormalizacaoAtual) * 100.0f);
                        if (reducao > 0 && _fatorNormalizacaoAtual < 0.999f)
                        {
                            statusNormalizacao = $"Ajuste no volume: -{reducao}%";
                        }
                    }
                }
                catch (Exception ex)
                {
                    GravarLog($"[NORM] Falha ao obter referencia de normalizacao da lista: {ex.Message}");
                    _fatorNormalizacaoAtual = 1.0f;
                }

                GravarLog("[NORM] TrackId=" + track.Id + " Source=MAXVOL Factor=" +
                    FormatarNumeroNormalizacao(_fatorNormalizacaoAtual));
            }
            else if (NormalizacaoAtiva && track != null)
            {
                origemNormalizacao = "MAXVOL";
                GravarLog("[NORM] TrackId=" + track.Id + " Source=MAXVOL Factor=1");
            }

            float volumeEfetivoCalculado = _volumeManual * (NormalizacaoAtiva ? _fatorNormalizacaoAtual : 1.0f);
            if (System.Diagnostics.Debugger.IsAttached)
            {
                volumeEfetivoCalculado *= 0.02f;
            }

            if (volumeEfetivoCalculado < 0f)
                volumeEfetivoCalculado = 0f;

            if (volumeEfetivoCalculado > 1f)
                volumeEfetivoCalculado = 1f;

            GravarLog(
                "[NORM] ativa=" + NormalizacaoAtiva +
                "; trackId=" + (track != null ? track.Id.ToString() : "null") +
                "; trackMaxVol=" + (trackMaxVol.HasValue ? trackMaxVol.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "null") +
                "; listaMinMaxVol=" + (listaMinMaxVol.HasValue ? listaMinMaxVol.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : "null") +
                "; fator=" + _fatorNormalizacaoAtual.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) +
                "; volumeManual=" + _volumeManual.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) +
                "; volumeEfetivo=" + volumeEfetivoCalculado.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));

            System.Diagnostics.Debug.WriteLine(
                "[NORM/MAXVOL] Fator calculado ativa=" + NormalizacaoAtiva +
                " trackId=" + (track != null ? track.Id.ToString() : "null") +
                " source=" + origemNormalizacao +
                " trackMaxVol=" + (trackMaxVol.HasValue ? trackMaxVol.Value.ToString("0.###") : "null") +
                " listaMinMaxVol=" + (listaMinMaxVol.HasValue ? listaMinMaxVol.Value.ToString("0.###") : "null") +
                " fator=" + _fatorNormalizacaoAtual.ToString("0.###") +
                " status=" + (statusNormalizacao ?? "null"));

            if (!string.IsNullOrWhiteSpace(statusNormalizacao) || !_medindoMaxVolAtual)
            {
                NotificarStatusVolume(statusNormalizacao);
            }
            else
            {
                System.Diagnostics.Debug.WriteLine("[NORM/MAXVOL] Status nulo de normalização ignorado porque medição MaxVol está ativa.");
            }

            AplicarVolumeEfetivo();
        }

        private bool TentarCalcularFatorNormalizacaoLufs(Track track, out double fator,
            out double gainDesejadoDb, out double eqPositiveReserveDb, out double peakHeadroomDb, out double gainAplicadoDb)
        {
            fator = 1.0d;
            gainDesejadoDb = 0.0d;
            eqPositiveReserveDb = 0.0d;
            peakHeadroomDb = 0.0d;
            gainAplicadoDb = 0.0d;

            try
            {
                if (!AnaliseLoudnessValida(track))
                    return false;

                double loudnessLufs = track.LoudnessLufs.Value;
                double truePeakDb = track.TruePeakDb.Value;
                gainDesejadoDb = LoudnessTargetLufs - loudnessLufs;

                if (gainDesejadoDb <= 0.0d)
                {
                    gainAplicadoDb = gainDesejadoDb;
                }
                else
                {
                    eqPositiveReserveDb = CalcularEqPositiveReserveDb(track);

                    // A soma dos boosts positivos e conservadora: cada pico podera ter todos
                    // os filtros ativos atuando localmente. Assim reservamos esse valor inteiro.
                    peakHeadroomDb = LoudnessTruePeakCeilingDb - truePeakDb - eqPositiveReserveDb;
                    if (peakHeadroomDb < 0.0d)
                        peakHeadroomDb = 0.0d;

                    gainAplicadoDb = Math.Min(gainDesejadoDb, LoudnessMaximumPositiveGainDb);
                    gainAplicadoDb = Math.Min(gainAplicadoDb, peakHeadroomDb);
                }

                if (!EhNumeroValido(gainDesejadoDb) || !EhNumeroValido(eqPositiveReserveDb) ||
                    !EhNumeroValido(peakHeadroomDb) || !EhNumeroValido(gainAplicadoDb))
                    return false;

                fator = Math.Pow(10.0d, gainAplicadoDb / 20.0d);
                if (!EhNumeroValido(fator) || fator <= 0.0d)
                {
                    fator = 1.0d;
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                GravarLog("[NORM-LUFS] Falha no calculo; fallback MAXVOL: " + ex.Message);
                fator = 1.0d;
                gainDesejadoDb = 0.0d;
                eqPositiveReserveDb = 0.0d;
                peakHeadroomDb = 0.0d;
                gainAplicadoDb = 0.0d;
                return false;
            }
        }

        private static bool AnaliseLoudnessValida(Track track)
        {
            return track != null &&
                   track.LoudnessLufs.HasValue &&
                   track.TruePeakDb.HasValue &&
                   track.LoudnessAnalysisVersion.HasValue &&
                   track.LoudnessAnalysisVersion.Value == LoudnessAnalysisService.AnalysisVersion &&
                   EhNumeroValido(track.LoudnessLufs.Value) &&
                   EhNumeroValido(track.TruePeakDb.Value);
        }

        private double CalcularEqPositiveReserveDb(Track track)
        {
            int[] bandas = ObterBandasDaTrack(track);
            if (bandas == null)
                return 0.0d;

            double reservaDb = 0.0d;
            for (int i = 0; i < bandas.Length; i++)
            {
                if (bandas[i] > 0)
                    reservaDb += bandas[i];
            }

            return reservaDb;
        }

        private static bool EhNumeroValido(double valor)
        {
            return !double.IsNaN(valor) && !double.IsInfinity(valor);
        }

        private static void DefinirStatusNormalizacaoPorGanho(double gainAplicadoDb, ref string statusNormalizacao)
        {
            if (gainAplicadoDb < -0.05d)
            {
                statusNormalizacao = "Ajuste no volume: " + FormatarNumeroNormalizacao(gainAplicadoDb) + " dB";
            }
            else if (gainAplicadoDb > 0.05d)
            {
                statusNormalizacao = "Ajuste no volume: +" + FormatarNumeroNormalizacao(gainAplicadoDb) + " dB";
            }
        }

        private void GravarLogLoudnessLufs(Track track, double gainDesejadoDb, double eqPositiveReserveDb,
            double peakHeadroomDb, double gainAplicadoDb, double fator)
        {
            GravarLog("[NORM-LUFS] TrackId=" + track.Id +
                " Lufs=" + FormatarNumeroNormalizacao(track.LoudnessLufs.Value) +
                " TruePeak=" + FormatarNumeroNormalizacao(track.TruePeakDb.Value) +
                " Target=" + FormatarNumeroNormalizacao(LoudnessTargetLufs) +
                " Desired=" + FormatarNumeroNormalizacao(gainDesejadoDb) +
                " EqReserve=" + FormatarNumeroNormalizacao(eqPositiveReserveDb) +
                " PeakHeadroom=" + FormatarNumeroNormalizacao(peakHeadroomDb) +
                " Applied=" + FormatarNumeroNormalizacao(gainAplicadoDb) +
                " Factor=" + FormatarNumeroNormalizacao(fator) +
                " Source=LUFS");
        }

        private static string FormatarNumeroNormalizacao(double valor)
        {
            return valor.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
        }

        public void RecalcularNormalizacaoAtual()
        {
            AtualizarFatorNormalizacaoAtual(CurrentTrack);
        }

        private void AplicarVolumeEfetivo()
        {
            if (_volumeProvider == null)
                return;

            float fator = NormalizacaoAtiva ? _fatorNormalizacaoAtual : 1.0f;
            float volumeEfetivo = _volumeManual * fator;
            float volumeEfetivoFinal = volumeEfetivo;

            if (System.Diagnostics.Debugger.IsAttached)
            {
                volumeEfetivoFinal *= 0.02f; // Baixinho enquanto programa
                GravarLog("[DEBUG] Volume IDE limitado.");
            }

            if (volumeEfetivoFinal < 0f)
                volumeEfetivoFinal = 0f;

            if (volumeEfetivoFinal > 1f)
                volumeEfetivoFinal = 1f;

            _volumeProvider.Volume = volumeEfetivoFinal;
            GravarLog($"[NORM] AplicarVolumeEfetivo fator={fator:0.###}; volumeManual={_volumeManual:0.###}; volumeEfetivo={volumeEfetivoFinal:0.###}");
        }

        private bool ArquivoNaoEncontrado(Exception ex)
        {
            if (ex == null) return false;

            if (ex.HResult == unchecked((int)0x80070002))
            {
                return true;
            }

            return ex.Message != null &&
                   ex.Message.IndexOf("arquivo especificado", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void NotificarStatusCue(string mensagem)
        {
            try { OnStatusCueChanged?.Invoke(mensagem); }
            catch (Exception ex) { GravarLog($"Erro em OnStatusCueChanged: {ex.Message}"); }
        }

        private void NotificarStatusVolume(string mensagem)
        {
            try
            {
                StatusVolumeChanged?.Invoke(mensagem);
            }
            catch (Exception ex)
            {
                GravarLog($"Erro em StatusVolumeChanged: {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"[NORM/MAXVOL ERRO] StatusVolumeChanged: {ex}");
            }
        }

        private void NotificarWaveform(float[] data)
        {
            try { WaveformDataReceived?.Invoke(this, data); }
            catch (Exception ex) { GravarLog($"Erro em WaveformDataReceived: {ex.Message}"); }
        }

        private void NotificarStereoWaveform(StereoWaveformData data)
        {
            try { StereoWaveformDataReceived?.Invoke(this, data); }
            catch (Exception ex) { GravarLog($"Erro em StereoWaveformDataReceived: {ex.Message}"); }
        }

        private void NotificarFft(float[] data)
        {
            try { FftDataReceived?.Invoke(this, data); }
            catch (Exception ex) { GravarLog($"Erro em FftDataReceived: {ex.Message}"); }
        }

        private void NotificarTrackChanged(Track track)
        {
            try { TrackChanged?.Invoke(this, track); }
            catch (Exception ex) { GravarLog($"Erro em TrackChanged: {ex.Message}"); }
        }

        private void NotificarTrackVezAtualizada(int trackId, int novaVez)
        {
            try
            {
                TrackVezAtualizada?.Invoke(trackId, novaVez);
            }
            catch (Exception ex)
            {
                GravarLog($"Erro em TrackVezAtualizada: {ex.Message}");
            }
        }

        private void NotificarHistoricoRegistrado(int trackId, DateTime dataConclusao)
        {
            try
            {
                TrackHistoricoRegistrado?.Invoke(trackId, dataConclusao);
            }
            catch (Exception ex)
            {
                GravarLog($"Erro em TrackHistoricoRegistrado: {ex.Message}");
            }
        }

        private void NotificarTrackFinishedNaturally(Track track)
        {
            try { TrackFinishedNaturally?.Invoke(this, track); }
            catch (Exception ex) { GravarLog($"Erro em TrackFinishedNaturally: {ex.Message}"); }
        }

        private void NotificarPlaybackError(Track track, string mensagem)
        {
            try { PlaybackError?.Invoke(this, new Tuple<Track, string>(track, mensagem)); }
            catch (Exception ex) { GravarLog($"Erro em PlaybackError: {ex.Message}"); }
        }

        private void NotificarTrocaPlaylist(int playlistId)
        {
            try { SolicitarTrocaDePlaylist?.Invoke(this, playlistId); }
            catch (Exception ex) { GravarLog($"Erro em SolicitarTrocaDePlaylist: {ex.Message}"); }
        }

        private bool NotificarRetornoNormalAposFimNatural(int? playlistId)
        {
            RetornoAposFimNaturalEmAndamento = true;
            try
            {
                if (playlistId.HasValue && playlistId.Value > 0)
                {
                    GravarLog($"[AE-RETORNO-PROGRAMACAO] Evento=Transicao DestinoPlaylistId={playlistId.Value} Modo=ReproducaoNormal");
                    if (SolicitarTrocaDePlaylist == null)
                        return false;

                    NotificarTrocaPlaylist(playlistId.Value);
                    return true;
                }

                GravarLog("[AE-RETORNO-PROGRAMACAO] Evento=Transicao DestinoPlaylistId=null Modo=FallbackNormal");
                if (SolicitarRetornoNormalAposFimNatural == null)
                    return false;

                SolicitarRetornoNormalAposFimNatural.Invoke(this, 0);
                return true;
            }
            catch (Exception ex)
            {
                GravarLog($"[AE-RETORNO-PROGRAMACAO] Evento=Falha Etapa=Transicao Motivo={ex.Message}");
                return false;
            }
            finally
            {
                RetornoAposFimNaturalEmAndamento = false;
            }
        }

        public void AdicionarParaApagarDepois(string caminho, string banda)
        {
            using (var connection = Database.GetConnection())
            {
                connection.Open();
                string sql = "INSERT INTO ApagarMusicas (Lugar, Banda) VALUES (@Lugar, @Banda)";
                using (var command = new SQLiteCommand(sql, connection))
                {
                    command.Parameters.AddWithValue("@Lugar", caminho);
                    command.Parameters.AddWithValue("@Banda", banda);
                    command.ExecuteNonQuery();
                }
            }
        }

        public void RemoverMusicaDefinitivamente(int trackId)
        {
            using (var connection = Database.GetConnection())
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        var cmd1 = new SQLiteCommand("DELETE FROM PlaylistTracks WHERE TrackId = @Id", connection, transaction);
                        cmd1.Parameters.AddWithValue("@Id", trackId);
                        cmd1.ExecuteNonQuery();

                        var cmd2 = new SQLiteCommand("DELETE FROM Tracks WHERE Id = @Id", connection, transaction);
                        cmd2.Parameters.AddWithValue("@Id", trackId);
                        cmd2.ExecuteNonQuery();

                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }
    }
}
