using UnityEngine;
using UnityEngine.EventSystems;

namespace DiosPunk.Flow
{
    /// <summary>
    /// Transición entre el Menú Principal y el Selector de Niveles, replicando el paneo de cámara de Animación_ux.mp4
    /// (4,5 s a 4,95 s del video): todo el collage se desliza hacia la izquierda, la ilustración del guitarrista pasa de largo
    /// (se ve el mástil) y la hoja de NIVELES entra desde el borde derecho; después, el cable jack entra desde la derecha y se
    /// enchufa en el primer nivel. Volver hace el recorrido inverso.
    ///
    /// Un único progreso p (0 = menú, 1 = selector) se mueve hacia su objetivo a velocidad fija y cada capa lo mapea con su
    /// propia curva y desplazamiento (paralaje). Como p avanza hacia el objetivo actual, un cambio de estado a mitad de camino
    /// (Escape) invierte la animación sin saltos. El Update solo corre mientras hay movimiento y no genera garbage.
    ///
    /// Mientras p no es 0 ni 1 ambas pantallas están bloqueadas (CanvasGroup: interactable y blocksRaycasts en false, que
    /// respetan UiInputGuard, los sonidos de hover y el cable). Al llegar a un extremo se desbloquea la pantalla activa y se le
    /// da el foco. Cualquier otro cambio de estado (arranque de la escena, volver de Opciones, calibración) ajusta las capas de
    /// inmediato, sin animar.
    /// </summary>
    public sealed class MenuPanTransition : MonoBehaviour
    {
        [SerializeField] private FlowControllerBase _flow;

        [Header("Menú principal (sale hacia la izquierda)")]
        [Tooltip("Capas del menú que se deslizan juntas (banner del logo y botones con su cable).")]
        [SerializeField] private RectTransform[] _menuLayers = System.Array.Empty<RectTransform>();
        [Tooltip("Grupo de los botones del menú: se bloquea cuando el menú no es la pantalla activa.")]
        [SerializeField] private CanvasGroup _menuGroup;
        [SerializeField] private float _menuExitX = -1920f;

        [Header("Ilustración (paneo con paralaje)")]
        [SerializeField] private RectTransform _illustrationPan;
        [Tooltip("Desplazamiento de la ilustración entre el menú y el selector (px).")]
        [SerializeField] private float _illustrationPanX = -1148f;

        [Header("Selector de niveles (entra desde la derecha)")]
        [SerializeField] private RectTransform _levelLayer;
        [SerializeField] private CanvasGroup _levelGroup;
        [Tooltip("Cuánto se aparta la hoja hacia la derecha cuando el selector está oculto (px).")]
        [SerializeField] private float _levelEnterX = 800f;
        [Tooltip("Cable jack del selector: entra desde la derecha tras terminar el paneo.")]
        [SerializeField] private SelectionMarker _levelCable;
        [Tooltip("Botón que recibe el foco al abrir el selector.")]
        [SerializeField] private GameObject _levelDefaultSelection;
        [Tooltip("Botón que recibe el foco al volver al menú.")]
        [SerializeField] private GameObject _menuDefaultSelection;
        [Tooltip("Animador de la entrada del menú: si la escena arranca directo en el selector se completa de inmediato.")]
        [SerializeField] private MenuIntroAnimator _menuIntro;

        [Header("Tiempos (s)")]
        [Tooltip("Duración del recorrido completo del paneo (el video lo hace en ~0,45 s).")]
        [SerializeField, Min(0.1f)] private float _panSeconds = 0.5f;
        [Tooltip("Pausa entre el final del paneo y la entrada del cable (en el video, ~0,3 s).")]
        [SerializeField, Min(0f)] private float _cableDelaySeconds = 0.3f;
        [SerializeField, Min(0.05f)] private float _cableSlideSeconds = 0.35f;
        [SerializeField] private float _cableStartOffsetX = 420f;

        // La hoja entra algo después de que arranca el paneo y frena al llegar (en el video aparece a los ~0,25 del recorrido).
        private const float LevelLag = 0.25f;

        private float _p;          // 0 = menú, 1 = selector
        private float _target;
        private bool _moving;
        private float _cableTimer; // > 0: cuenta atrás para que entre el cable
        private bool _firstEventSeen;

        /// <summary>true mientras el paneo (o la espera de la entrada del cable) está en curso: se silencian los hover de la UI.</summary>
        public static bool IsPlaying { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => IsPlaying = false;

        private void OnEnable()
        {
            _flow.Machine.Changed += OnStateChanged;
        }

        private void OnDisable()
        {
            _flow.Machine.Changed -= OnStateChanged;
            _moving = false;
            _cableTimer = 0f;
            IsPlaying = false;
        }

        private void OnStateChanged(GameState previous, GameState next)
        {
            bool first = !_firstEventSeen;
            _firstEventSeen = true;

            bool toLevel = next == GameState.LevelSelect;
            bool toMenu = next == GameState.MainMenu;
            if (!toLevel && !toMenu) return; // otras pantallas (Opciones, Créditos...) tapan este bloque: nada que animar

            bool animate = !first && ((previous == GameState.MainMenu && toLevel) || (previous == GameState.LevelSelect && toMenu));
            _target = toLevel ? 1f : 0f;

            if (!animate)
            {
                // Arranque de la escena (p. ej. "Selector" desde el gameplay), regreso desde otra pantalla o estado repetido.
                if (toLevel && _menuIntro != null) _menuIntro.CompleteNow();
                SnapTo(_target);
                return;
            }

            // Arranca (o invierte) el paneo: ambas pantallas se bloquean, el cable se esconde y el foco se suelta.
            _moving = true;
            _cableTimer = 0f;
            IsPlaying = true;
            SetInput(false, false);
            if (_levelCable != null) _levelCable.gameObject.SetActive(false);
            EventSystem es = EventSystem.current;
            if (es != null) es.SetSelectedGameObject(null);
        }

        private void Update() => Step(Time.unscaledDeltaTime);

        /// <summary>
        /// Avanza la transición dt segundos. Update lo llama con el tiempo sin escalar; es público para poder probar la secuencia
        /// con pasos de tiempo exactos. No hace nada (ni genera garbage) cuando no hay movimiento ni espera del cable.
        /// </summary>
        public void Step(float dt)
        {
            if (_moving)
            {
                _p = Mathf.MoveTowards(_p, _target, dt / _panSeconds);
                Apply(_p);
                if (Mathf.Approximately(_p, _target)) Arrived();
                return;
            }

            if (_cableTimer > 0f)
            {
                _cableTimer -= dt;
                if (_cableTimer <= 0f) EnterCable(true);
            }
        }

        /// <summary>Progreso actual: 0 = menú, 1 = selector.</summary>
        public float Progress => _p;

        private void Arrived()
        {
            _moving = false;
            if (_target >= 1f)
            {
                SetInput(false, true);
                _cableTimer = _cableDelaySeconds; // IsPlaying sigue en true hasta que entre el cable
                if (_cableTimer <= 0f) EnterCable(true);
            }
            else
            {
                IsPlaying = false;
                SetInput(true, false);
                SelectGameObject(_menuDefaultSelection);
            }
        }

        // Entra el cable: se activa (OnEnable lo coloca y selecciona el nivel por defecto) y se desliza desde la derecha.
        private void EnterCable(bool slide)
        {
            IsPlaying = false;
            if (_levelCable != null)
            {
                _levelCable.gameObject.SetActive(true);
                if (slide) _levelCable.SlideIn(new Vector2(_cableStartOffsetX, 0f), _cableSlideSeconds);
            }
            SelectGameObject(_levelDefaultSelection);
        }

        /// <summary>Coloca todas las capas en un extremo sin animar (0 = menú, 1 = selector) y deja activa esa pantalla.</summary>
        public void SnapTo(float p)
        {
            _moving = false;
            _cableTimer = 0f;
            IsPlaying = false;
            _p = p;
            Apply(p);

            bool level = p >= 1f;
            SetInput(!level, level);
            if (_levelCable != null)
            {
                _levelCable.gameObject.SetActive(level);
                if (level) EnterCable(false);
            }
        }

        private void Apply(float p)
        {
            float panE = EaseInOutCubic(p);
            float levelE = EaseOutCubic(Mathf.Clamp01((p - LevelLag) / (1f - LevelLag)));

            for (int i = 0; i < _menuLayers.Length; i++)
            {
                if (_menuLayers[i] != null) _menuLayers[i].anchoredPosition = new Vector2(_menuExitX * panE, 0f);
            }
            if (_illustrationPan != null) _illustrationPan.anchoredPosition = new Vector2(_illustrationPanX * panE, 0f);
            if (_levelLayer != null) _levelLayer.anchoredPosition = new Vector2(_levelEnterX * (1f - levelE), 0f);
        }

        private void SetInput(bool menu, bool level)
        {
            if (_menuGroup != null)
            {
                _menuGroup.interactable = menu;
                _menuGroup.blocksRaycasts = menu;
            }
            if (_levelGroup != null)
            {
                _levelGroup.interactable = level;
                _levelGroup.blocksRaycasts = level;
            }
        }

        private static void SelectGameObject(GameObject go)
        {
            EventSystem es = EventSystem.current;
            if (es != null && go != null && go.activeInHierarchy) es.SetSelectedGameObject(go);
        }

        private static float EaseInOutCubic(float t)
        {
            return t < 0.5f ? 4f * t * t * t : 1f - Mathf.Pow(-2f * t + 2f, 3f) * 0.5f;
        }

        private static float EaseOutCubic(float t)
        {
            float u = 1f - t;
            return 1f - u * u * u;
        }
    }
}
