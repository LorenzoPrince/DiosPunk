using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Pool;

namespace DiosPunk.Rhythm
{
    /// <summary>
    /// Pista de 4 carriles: spawnea notas desde un ObjectPool según el SongClock, las desplaza hacia la
    /// barra de impacto, juzga los inputs (Perfect / Good / Miss) y notifica por eventos.
    /// El transform de este objeto es la raíz de la pista (las notas son hijas suyas).
    /// Sin allocations en Update: listas preasignadas, sin LINQ, sin lambdas ni boxing en el loop.
    /// </summary>
    public sealed class RhythmTrackController : MonoBehaviour
    {
        private static readonly Comparison<NoteData> s_byTime =
            (a, b) => a.targetTimeDSP.CompareTo(b.targetTimeDSP);

        [Header("Dependencias")]
        [SerializeField] private SongClock _clock;
        [SerializeField] private RhythmInputReader _input;
        [SerializeField] private SongData _song;
        [SerializeField] private NoteView _notePrefab;

        [Header("Geometría de pista (espacio local)")]
        [SerializeField] private float _hitLineY = -3.5f;
        [SerializeField] private float _spawnY = 6f;
        [SerializeField] private float _laneSpacing = 1.9f;
        [Tooltip("Velocidad de caída en unidades por segundo.")]
        [SerializeField, Min(0.1f)] private float _noteSpeed = 8f;

        [Header("Colores de carril (0 rojo, 1 amarillo, 2 verde, 3 azul)")]
        [SerializeField] private Color[] _laneColors = LaneStyle.CreateDefaultColors();

        [Header("Juicio")]
        [SerializeField] private HitWindows _windows = HitWindows.Default;

        [Tooltip("Ventanas más permisivas mientras el Modo Punk está activo.")]
        [SerializeField] private HitWindows _punkWindows = HitWindows.Punk;

        [Header("Pool")]
        [SerializeField, Min(1)] private int _poolPrewarm = 32;
        [SerializeField, Min(1)] private int _poolMaxSize = 128;

        [SerializeField] private bool _playOnStart = true;

        [Header("Debug")]
        [SerializeField] private bool _drawWindowGizmos = true;

        private ObjectPool<NoteView> _pool;
        private NoteData[] _notes = Array.Empty<NoteData>();
        private readonly List<NoteView> _active = new List<NoteView>(64);
        // Notas alargadas en curso (cabeza acertada, tecla mantenida): una por carril, fuera de _active.
        private readonly NoteView[] _holding = new NoteView[RhythmInputReader.LaneCount];
        private int _holdCount;
        private int _nextSpawn;
        private double _lookaheadSeconds;
        private double _lateWindowSeconds; // más allá de esto sin pulsar = Miss (borde exterior de la ventana Bad)
        private bool _running;
        private bool _permissive;
        private float _speedMultiplier = 1f;
        private SongData _notesBuiltFor;

        // Escenario con arte definitivo (perspectiva): null = pista recta placeholder.
        private StageTheme _stage;
        // Proyección cónica (ver Project): relación de profundidad lejos/cerca y normalización de la curva.
        private float _depthRatio = 1f;
        private float _conicNorm = 1f;
        private float _perspectiveStrength;

        /// <summary>Resultado de un juicio: tipo, carril y delta en ms (negativo = temprano, positivo = tarde).</summary>
        public event Action<HitType, int, float> NoteJudged;

        /// <summary>Se dispara cuando se spawnearon y resolvieron todas las notas.</summary>
        public event Action SongFinished;

        /// <summary>Se dispara al iniciar o reiniciar la canción (las estadísticas ya fueron reseteadas).</summary>
        public event Action SongStarted;

        /// <summary>Se dispara al pausar.</summary>
        public event Action SongPaused;

        /// <summary>Se dispara al detener la canción (salida, Game Over o resultados).</summary>
        public event Action SongStopped;

        public bool IsRunning => _running;
        public bool IsPaused => _clock.IsPaused;
        public SongClock Clock => _clock;
        /// <summary>Ventanas vigentes (las permisivas mientras el Modo Punk está activo).</summary>
        public HitWindows Windows => _permissive ? _punkWindows : _windows;
        public RhythmStats Stats { get; } = new RhythmStats();
        public int TotalNotes => _notes.Length;
        /// <summary>Juicios totales de la canción: uno por nota más el cierre de cada nota alargada.</summary>
        public int TotalJudgements => _notes.Length + _holdCount;

        /// <summary>
        /// Duración de la pista en segundos desde el primer sample del audio: el mayor entre la última nota (más un
        /// pequeño margen) y la duración del AudioClip. El nivel termina al resolverse la última nota y llegar a este
        /// instante. 0 si no hay canción cargada.
        /// </summary>
        public float DurationSeconds { get; private set; }

        /// <summary>Instante (s desde el primer sample del audio) de la primera nota del chart; 0 si no hay notas.</summary>
        public double FirstNoteTime => _notes.Length > 0 ? _notes[0].targetTimeDSP : 0.0;

        /// <summary>BPM de la canción cargada (120 si no hay).</summary>
        public float SongBpm => _song != null ? _song.Bpm : 120f;

        /// <summary>false si la canción tiene música real: no se disparan los SFX sintéticos de acierto (Perfect / Good).</summary>
        public bool UseHitPlaceholderSfx => _song == null || _song.UseHitPlaceholderSfx;
        public int ActiveNoteCount => _active.Count;
        public NoteView GetActiveNote(int index) => _active[index];

        public Color GetLaneColor(int lane)
        {
            return _laneColors != null && lane >= 0 && lane < _laneColors.Length ? _laneColors[lane] : Color.white;
        }

        private void Awake()
        {
            BuildNoteList();

            _pool = new ObjectPool<NoteView>(
                CreateNote, OnGetNote, OnReleaseNote, OnDestroyNote,
                collectionCheck: false, defaultCapacity: _poolPrewarm, maxSize: _poolMaxSize);

            // Prewarm: evita instanciar durante el gameplay.
            var warm = new NoteView[_poolPrewarm];
            for (int i = 0; i < warm.Length; i++) warm[i] = _pool.Get();
            for (int i = 0; i < warm.Length; i++) _pool.Release(warm[i]);

            RecomputeDerived();
        }

        private void OnEnable()
        {
            _input.LanePressed += OnLanePressed;
            _input.LaneReleased += OnLaneReleased;
        }

        private void OnDisable()
        {
            _input.LanePressed -= OnLanePressed;
            _input.LaneReleased -= OnLaneReleased;
        }

        private void Start()
        {
            if (_playOnStart) StartSong();
        }

        private void OnDestroy()
        {
            _pool?.Dispose();
        }

        private void OnValidate()
        {
            RecomputeDerived();
        }

        /// <summary>Cambia la canción (recalcula la lista de notas). Llamar antes de StartSong.</summary>
        public void LoadSong(SongData song)
        {
            // Reintentar la misma canción no reconstruye la lista (evita basura en cada reinicio).
            if (song == _notesBuiltFor && song != null) return;

            _song = song;
            BuildNoteList();
        }

        /// <summary>
        /// Aplica la geometría y el arte de notas de un escenario definitivo: línea de impacto, punto de nacimiento,
        /// velocidad base, perspectiva (las notas convergen hacia el fondo y se achican) y sprites por carril.
        /// Solo cambia lo visual: el juicio sigue dependiendo de tiempos. Llamar antes de iniciar la canción.
        /// </summary>
        public void ApplyStage(StageTheme stage)
        {
            _stage = stage;
            if (stage == null) return;

            _hitLineY = stage.HitLineY;
            _spawnY = stage.SpawnY;
            _noteSpeed = stage.NoteSpeed;
            _depthRatio = stage.DepthRatio;
            _conicNorm = 1f / (1f - 1f / _depthRatio);
            _perspectiveStrength = stage.PerspectiveStrength;
            RecomputeDerived();
        }

        /// <summary>Multiplicador de velocidad de caída (dificultad). Solo afecta lo visual: el juicio usa tiempos.</summary>
        public void SetSpeedMultiplier(float multiplier)
        {
            _speedMultiplier = Mathf.Clamp(multiplier, 0.5f, 2f);
            RecomputeDerived();
        }

        /// <summary>Activa o desactiva las ventanas de impacto permisivas (Modo Punk).</summary>
        public void SetPermissiveWindows(bool permissive)
        {
            if (_permissive == permissive) return;
            _permissive = permissive;
            RecomputeDerived();
        }

        public void StartSong()
        {
            ReleaseAllActive();
            _nextSpawn = 0;
            Stats.Reset();
            _running = true;
            _clock.Play(_song.AudioClip, _song.PunkStemClip, _song.LeadInSeconds);
            SongStarted?.Invoke();
        }

        /// <summary>Reinicia la pista desde t = 0 (primer compás).</summary>
        public void RestartSong() => StartSong();

        public void StopSong()
        {
            _running = false;
            _clock.Stop();
            ReleaseAllActive();
            SongStopped?.Invoke();
        }

        public void PauseSong()
        {
            if (!_running || _clock.IsPaused) return;
            _clock.Pause();
            SongPaused?.Invoke();
        }

        public void ResumeSong()
        {
            if (!_running || !_clock.IsPaused) return;
            _clock.Resume();
        }

        public void TogglePause()
        {
            if (_clock.IsPaused) ResumeSong();
            else PauseSong();
        }

        private void Update()
        {
            if (!_running || _clock.IsPaused) return;

            // SongClock tiene execution order -100: SongTime/JudgementTime ya están refrescados.
            double songTime = _clock.SongTime;

            SpawnDueNotes(songTime);
            ProcessLateMisses(_clock.JudgementTime);

            // Un suscriptor (p. ej. Game Over) pudo detener la canción durante el juicio.
            if (!_running) return;

            ProcessHoldCompletions(_clock.JudgementTime);
            if (!_running) return;

            UpdateNotePositions(songTime);

            // El nivel termina al resolverse la última nota Y al acabar el audio (clip.length): no se corta el final del tema.
            if (_nextSpawn >= _notes.Length && _active.Count == 0 && !AnyHolding() && songTime >= DurationSeconds)
            {
                _running = false;
                SongFinished?.Invoke();
            }
        }

        // ---------- Spawn / movimiento ----------

        private void SpawnDueNotes(double songTime)
        {
            while (_nextSpawn < _notes.Length &&
                   _notes[_nextSpawn].targetTimeDSP - songTime <= _lookaheadSeconds)
            {
                NoteData data = _notes[_nextSpawn];
                NoteView view = _pool.Get();
                view.Init(data.laneIndex, data.targetTimeDSP, data.isDebuffNote, GetLaneColor(data.laneIndex), data.durationSeconds);
                if (_stage != null) view.SetArt(_stage.Notes[data.laneIndex], _stage.ArtScale, data.isDebuffNote);
                PlaceNote(view, songTime);
                _active.Add(view);
                _nextSpawn++;
            }
        }

        private void UpdateNotePositions(double songTime)
        {
            for (int i = 0; i < _active.Count; i++) PlaceNote(_active[i], songTime);
            for (int lane = 0; lane < _holding.Length; lane++)
            {
                if (_holding[lane] != null) PlaceNote(_holding[lane], songTime);
            }
        }

        /// <summary>
        /// Fracción LINEAL del recorrido para un tiempo restante hasta el impacto: 0 en la línea de impacto, 1 en el punto
        /// de nacimiento. Es proporcional al tiempo (la "profundidad" real sobre la pista) y no a la posición en pantalla.
        /// </summary>
        private float TimeToDepth(double secondsToHit)
        {
            return (float)(secondsToHit * _noteSpeed * _speedMultiplier) / (_spawnY - _hitLineY);
        }

        /// <summary>
        /// Proyección perspectiva cónica de la pista (ADR-050). La nota avanza a velocidad constante en profundidad:
        /// z(w) = 1 + (r − 1)·w, con r = relación de profundidad lejos/cerca medida en la convergencia de los carriles de
        /// Highway.png (r = ancho de carriles abajo / arriba). En pantalla el desplazamiento y el tamaño van como 1/z:
        /// u = (1 − 1/z) / (1 − 1/r) y escala = 1/z. Al fondo la nota es chica y avanza despacio; cerca de la línea se agranda
        /// y acelera, como un objeto real que se acerca a velocidad uniforme. w = 0 ⇔ u = 0 (el instante de impacto no
        /// cambia) y w = 1 ⇔ u = 1 (nace en el mismo punto). _perspectiveStrength mezcla con el mapeo lineal anterior (0).
        /// </summary>
        private void Project(float w, out float u, out float scale)
        {
            float z = 1f + (_depthRatio - 1f) * w;
            if (z < 0.5f) z = 0.5f; // notas que ya cruzaron la línea (ventana tardía): sin dividir por ~0
            float inv = 1f / z;
            float conicU = (1f - inv) * _conicNorm;

            u = Mathf.LerpUnclamped(w, conicU, _perspectiveStrength);
            float linearScale = Mathf.LerpUnclamped(1f, _stage.NoteTopScale, w);
            scale = Mathf.Clamp(Mathf.LerpUnclamped(linearScale, inv, _perspectiveStrength), 0.05f, 1.15f);
        }

#if UNITY_EDITOR
        /// <summary>Solo editor: coloca una nota como en juego para un tiempo de canción dado (renders de verificación).</summary>
        public void EditorPreviewPlace(NoteView view, double songTime) => PlaceNote(view, songTime);
#endif

        private void PlaceNote(NoteView view, double songTime)
        {
            // Nota alargada mantenida: la cabeza queda fija en la línea de impacto y la cola se consume.
            float wHead = view.IsHolding ? 0f : TimeToDepth(view.TargetTime - songTime);
            float wEnd = 0f;
            if (view.IsHold)
            {
                wEnd = TimeToDepth(view.EndTime - songTime);
                if (wEnd > 1f) wEnd = 1f; // la cola sale del extremo lejano de la pista
                if (wEnd < wHead) wEnd = wHead;
            }

            if (_stage != null)
            {
                // Perspectiva: la X sigue la recta del carril dibujado y la nota se achica hacia el fondo.
                int lane = view.LaneIndex;
                Project(wHead, out float u, out float scale);
                float x = Mathf.LerpUnclamped(_stage.LaneBottomX[lane], _stage.LaneTopX[lane], u);
                float y = Mathf.LerpUnclamped(_hitLineY, _spawnY, u);
                view.SetPlacement(x, y, scale);

                if (view.IsHold)
                {
                    Project(wEnd, out float ue, out float scaleEnd);
                    view.SetTail(Mathf.LerpUnclamped(_stage.LaneBottomX[lane], _stage.LaneTopX[lane], ue),
                        Mathf.LerpUnclamped(_hitLineY, _spawnY, ue), scaleEnd);
                }
                return;
            }

            float flatX = (view.LaneIndex - (RhythmInputReader.LaneCount - 1) * 0.5f) * _laneSpacing;
            float span = _spawnY - _hitLineY;
            view.SetPosition(flatX, _hitLineY + wHead * span);
            if (view.IsHold) view.SetTail(flatX, _hitLineY + wEnd * span, 1f);
        }

        // ---------- Juicio ----------

        private void ProcessLateMisses(double judgementTime)
        {
            // _active está ordenada por tiempo objetivo: solo la cabeza puede haberse pasado de la ventana.
            while (_active.Count > 0)
            {
                NoteView head = _active[0];
                double late = judgementTime - head.TargetTime;
                if (late <= _lateWindowSeconds) break;

                _active.RemoveAt(0);
                int lane = head.LaneIndex;
                bool hold = head.IsHold;
                _pool.Release(head);
                Report(HitType.Miss, lane, (float)(late * 1000.0));
                // Nota alargada sin tocar: el cierre tampoco se logra (Miss). Cada hold aporta siempre 2 juicios.
                if (hold && _running) Report(HitType.Miss, lane, 0f);
                if (!_running) return;
            }
        }

        private void OnLanePressed(int lane, double inputRealtime)
        {
            if (!_running || _clock.IsPaused) return;
            if (_holding[lane] != null) return; // el carril está ocupado por una nota alargada en curso

            // Primera nota (la más próxima en el tiempo) de ese carril.
            int index = -1;
            for (int i = 0; i < _active.Count; i++)
            {
                if (_active[i].LaneIndex == lane) { index = i; break; }
            }
            if (index < 0) return;

            NoteView view = _active[index];
            double deltaMs = (_clock.InputRealtimeToSongTime(inputRealtime) - view.TargetTime) * 1000.0;

            HitType result = Windows.Judge(deltaMs);
            if (result == HitType.None) return;

            _active.RemoveAt(index);

            if (view.IsHold && (result == HitType.Perfect || result == HitType.Good))
            {
                // Cabeza acertada: empieza el mantenido. El cierre se juzga al soltar o al llegar al final.
                _holding[lane] = view;
                view.SetHolding(true);
                Report(result, lane, (float)deltaMs);
                return;
            }

            bool brokenHold = view.IsHold;
            _pool.Release(view);
            Report(result, lane, (float)deltaMs);
            // Cabeza con Bad / Miss temprano: el hold no arranca y su cierre cuenta como Miss.
            if (brokenHold && _running) Report(HitType.Miss, lane, 0f);
        }

        private void OnLaneReleased(int lane, double inputRealtime)
        {
            // En pausa se ignora (abrir el menú no debe cortar el hold); el cierre sigue esperando al reanudar.
            if (!_running || _clock.IsPaused) return;
            NoteView view = _holding[lane];
            if (view == null) return;

            double releaseTime = _clock.InputRealtimeToSongTime(inputRealtime);
            double remaining = view.EndTime - releaseTime;
            if (remaining <= HoldReleaseToleranceSeconds) CompleteHold(lane, HitType.Perfect, 0f);
            else CompleteHold(lane, HitType.Miss, (float)(-remaining * 1000.0)); // soltó antes: corta la cola
        }

        /// <summary>Tolerancia al soltar antes del final: la ventana Good vigente (115 ms; 145 con Modo Punk).</summary>
        private double HoldReleaseToleranceSeconds => Windows.goodMs * 0.001;

        // Mantenida hasta el final: el cierre se concede en el instante exacto (tiempo de juicio, con la latencia aplicada).
        private void ProcessHoldCompletions(double judgementTime)
        {
            for (int lane = 0; lane < _holding.Length; lane++)
            {
                NoteView view = _holding[lane];
                if (view == null || judgementTime < view.EndTime) continue;
                CompleteHold(lane, HitType.Perfect, 0f);
                if (!_running) return;
            }
        }

        /// <summary>
        /// Cierre de una nota alargada: Perfect si se mantuvo hasta el final (delta 0: no altera la media de timing de las
        /// pulsaciones) o Miss si se soltó antes (rompe combo, resta vida, carga Punk de rescate).
        /// </summary>
        private void CompleteHold(int lane, HitType result, float deltaMs)
        {
            NoteView view = _holding[lane];
            _holding[lane] = null;
            view.SetHolding(false);
            _pool.Release(view);
            Report(result, lane, deltaMs);
        }

        private bool AnyHolding()
        {
            for (int lane = 0; lane < _holding.Length; lane++)
            {
                if (_holding[lane] != null) return true;
            }
            return false;
        }

        private void Report(HitType type, int lane, float deltaMs)
        {
            Stats.Record(type, deltaMs);
            NoteJudged?.Invoke(type, lane, deltaMs);
        }

        // ---------- Setup / pool ----------

        private void BuildNoteList()
        {
            NoteData[] source = _song != null ? _song.Notes : Array.Empty<NoteData>();
            var valid = new List<NoteData>(source.Length);

            for (int i = 0; i < source.Length; i++)
            {
                if (source[i].laneIndex < 0 || source[i].laneIndex >= RhythmInputReader.LaneCount)
                {
                    Debug.LogWarning($"[Rhythm] Nota {i} con lane {source[i].laneIndex} fuera de rango (0..3). Se ignora.", _song);
                    continue;
                }
                valid.Add(source[i]);
            }

            _notes = valid.ToArray();
            Array.Sort(_notes, s_byTime);
            _notesBuiltFor = _song;

            // La nota que termina más tarde (una alargada puede terminar después de la última cabeza).
            _holdCount = 0;
            double lastEnd = 0.0;
            for (int i = 0; i < _notes.Length; i++)
            {
                if (_notes[i].IsHold) _holdCount++;
                double end = _notes[i].targetTimeDSP + Math.Max(0f, _notes[i].durationSeconds);
                if (end > lastEnd) lastEnd = end;
            }
            float lastNote = _notes.Length > 0 ? (float)lastEnd + 0.1f : 0f;

            // La duración real es la del audio (si es más larga que el chart): así el nivel y la barra de progreso
            // llegan al final del tema (p. ej. 83,2 s) y no a la última nota (78,5 s).
            float audioLength = _song != null && _song.AudioClip != null ? _song.AudioClip.length : 0f;
            DurationSeconds = Mathf.Max(lastNote, audioLength);
        }

        private void RecomputeDerived()
        {
            _lookaheadSeconds = (_spawnY - _hitLineY) / Mathf.Max(0.01f, _noteSpeed * _speedMultiplier);
            _lateWindowSeconds = Windows.badMs * 0.001;
        }

        private void ReleaseAllActive()
        {
            for (int i = 0; i < _active.Count; i++) _pool.Release(_active[i]);
            _active.Clear();
            for (int lane = 0; lane < _holding.Length; lane++)
            {
                if (_holding[lane] == null) continue;
                _holding[lane].SetHolding(false);
                _pool.Release(_holding[lane]);
                _holding[lane] = null;
            }
        }

        private NoteView CreateNote() => Instantiate(_notePrefab, transform);
        private static void OnGetNote(NoteView view) => view.gameObject.SetActive(true);
        private static void OnReleaseNote(NoteView view) => view.gameObject.SetActive(false);
        private static void OnDestroyNote(NoteView view) { if (view != null) Destroy(view.gameObject); }

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            float half = (RhythmInputReader.LaneCount - 1) * 0.5f;
            float halfWidth = half * _laneSpacing + _laneSpacing * 0.5f;

            Matrix4x4 previous = Gizmos.matrix;
            Gizmos.matrix = transform.localToWorldMatrix;

            // Carriles
            Gizmos.color = Color.cyan;
            for (int lane = 0; lane < RhythmInputReader.LaneCount; lane++)
            {
                float x = (lane - half) * _laneSpacing;
                Gizmos.DrawLine(new Vector3(x, _hitLineY, 0f), new Vector3(x, _spawnY, 0f));
            }

            // Barra de impacto
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(new Vector3(-halfWidth, _hitLineY, 0f), new Vector3(halfWidth, _hitLineY, 0f));

            if (_drawWindowGizmos)
            {
                // Distancia espacial = ms * 0.001 * velocidad. Arriba = nota temprana (aún no llegó a la barra).
                float perfectH = _windows.perfectMs * 0.001f * _noteSpeed;
                float goodH = _windows.goodMs * 0.001f * _noteSpeed;
                float earlyH = _windows.badMs * 0.001f * _noteSpeed;

                // Bad (entre Good y el borde exterior, temprano y tarde)
                DrawBand(halfWidth, _hitLineY + (goodH + earlyH) * 0.5f, earlyH - goodH, new Color(1f, 0.15f, 0.15f, 0.20f));
                DrawBand(halfWidth, _hitLineY - (goodH + earlyH) * 0.5f, earlyH - goodH, new Color(1f, 0.15f, 0.15f, 0.20f));
                // Good (±goodMs)
                DrawBand(halfWidth, _hitLineY, goodH * 2f, new Color(1f, 0.9f, 0.1f, 0.22f));
                // Perfect (±perfectMs)
                DrawBand(halfWidth, _hitLineY, perfectH * 2f, new Color(0.1f, 1f, 0.2f, 0.35f));

                UnityEditor.Handles.color = Color.white;
                UnityEditor.Handles.Label(transform.TransformPoint(new Vector3(halfWidth + 0.2f, _hitLineY + perfectH, 0f)),
                    "Perfect ±" + _windows.perfectMs.ToString("0") + " ms");
                UnityEditor.Handles.Label(transform.TransformPoint(new Vector3(halfWidth + 0.2f, _hitLineY + goodH, 0f)),
                    "Good ±" + _windows.goodMs.ToString("0") + " ms");
                UnityEditor.Handles.Label(transform.TransformPoint(new Vector3(halfWidth + 0.2f, _hitLineY + earlyH, 0f)),
                    "Bad ±" + _windows.badMs.ToString("0") + " ms");
            }

            Gizmos.matrix = previous;
        }

        private static void DrawBand(float halfWidth, float centerY, float height, Color color)
        {
            if (height <= 0f) return;
            Gizmos.color = color;
            Gizmos.DrawCube(new Vector3(0f, centerY, 0f), new Vector3(halfWidth * 2f, height, 0.01f));
        }
#endif
    }
}
