using UnityEngine;
using UnityEngine.EventSystems;

namespace DiosPunk.Flow
{
    /// <summary>
    /// Marca de selección del arte (cable de guitarra junto a las opciones del menú, subrayado con flecha en la pausa). Sigue
    /// al botón bajo el puntero o con el foco del teclado: cada botón lleva un SelectionMarkerTarget que le avisa. La posición
    /// se calcula en espacio de MUNDO a partir de los bordes del botón, así que funciona con cualquier anclaje (un botón
    /// anclado abajo a la derecha, otro arriba a la izquierda...) y con cualquier escala del canvas. Al mostrarse la pantalla
    /// se marca y se selecciona el botón por defecto (el teclado funciona desde el primer momento). El movimiento es un
    /// seguimiento suave que solo corre mientras hay un desplazamiento en curso: sin garbage.
    /// </summary>
    public sealed class SelectionMarker : MonoBehaviour
    {
        public enum Placement
        {
            /// <summary>A la izquierda del botón, con el extremo derecho del marcador tocando su borde izquierdo (cable del menú).</summary>
            LeftOfTarget,
            /// <summary>Debajo del botón, centrado y del ancho del botón (subrayado de la pausa).</summary>
            BelowTarget,
            /// <summary>
            /// Subrayado pegado a la palabra y flecha a su costado derecho. Se ancla por la LÍNEA del arte (no por el borde
            /// superior del sprite): su borde superior queda a _offset.y px bajo el borde inferior del botón (negativo =
            /// debajo), y el gancho y la flecha, en el extremo derecho del sprite, sobresalen _rightOverhang del ancho de la
            /// marca más allá del borde derecho del botón, sin cruzar las letras. Funciona con cualquier ancho de palabra.
            /// </summary>
            BelowTargetRight,
            /// <summary>
            /// A la derecha del botón, con la esquina superior izquierda del marcador sobre su borde derecho (cable del selector
            /// de niveles, que entra desde el borde derecho de la pantalla). _offset desplaza desde el centro vertical del botón
            /// (y positivo = arriba) para que el enchufe quede a la altura del texto.
            /// </summary>
            RightOfTarget
        }

        [SerializeField] private RectTransform _marker;
        [SerializeField] private Placement _placement;
        [Tooltip("Botón que se marca y se selecciona al mostrarse la pantalla.")]
        [SerializeField] private RectTransform _defaultTarget;
        [Tooltip("Desplazamiento fino respecto de la posición calculada (px del canvas).")]
        [SerializeField] private Vector2 _offset;
        [Tooltip("Solo BelowTarget: el marcador mide el ancho del botón por este factor.")]
        [SerializeField, Min(0.5f)] private float _widthFactor = 1.2f;
        [Tooltip("Solo BelowTargetRight: fracción del alto del sprite donde empieza (arriba) la línea del subrayado " +
                 "(Selección_Marca+Flecha: fila 41 de 64 = 0,64).")]
        [SerializeField, Range(0f, 1f)] private float _underlineTopFraction = 0.64f;
        [Tooltip("Solo BelowTargetRight: fracción del ancho de la marca que sobresale a la derecha del botón (el gancho y la " +
                 "flecha quedan al costado de la palabra).")]
        [SerializeField, Range(0f, 1f)] private float _rightOverhang = 0.4f;
        [Tooltip("Tiempo de seguimiento del movimiento (s). 0 = salto directo.")]
        [SerializeField, Min(0f)] private float _followSeconds = 0.1f;

        private RectTransform _current;
        private Vector3 _goal;
        private bool _moving;
        private float _slideSeconds; // > 0 mientras dura una entrada deslizada (SlideIn)

        private void OnEnable()
        {
            _moving = false;
            _slideSeconds = 0f;
            if (_defaultTarget == null) return;

            MoveTo(_defaultTarget, true);

            // Selección inicial: el foco del teclado arranca en el botón por defecto.
            EventSystem es = EventSystem.current;
            if (es != null) es.SetSelectedGameObject(_defaultTarget.gameObject);
        }

        /// <summary>
        /// Da el foco al botón por defecto si no hay ninguno válido seleccionado. Se llama al terminar la entrada animada del
        /// menú (durante ella la pantalla está bloqueada y la selección inicial no pudo asignarse).
        /// </summary>
        public void SelectDefaultIfNone()
        {
            EventSystem es = EventSystem.current;
            if (es == null || _defaultTarget == null) return;

            GameObject selected = es.currentSelectedGameObject;
            if (selected != null && !UiInputGuard.IsBlocked(selected.transform)) return;
            es.SetSelectedGameObject(_defaultTarget.gameObject);
        }

        /// <summary>Mueve la marca hacia un botón. snap = true la coloca de inmediato (sin seguimiento).</summary>
        public void MoveTo(RectTransform target, bool snap = false)
        {
            if (_marker == null || target == null) return;
            _current = target;

            // Escala del canvas: los desplazamientos y tamaños en px se pasan a unidades de mundo.
            float worldScale = _marker.lossyScale.x > 0f ? _marker.lossyScale.x : 1f;
            Rect r = target.rect;

            if (_placement == Placement.LeftOfTarget)
            {
                // Pivote a la derecha: el borde derecho del marcador queda sobre el borde izquierdo del botón.
                _marker.pivot = new Vector2(1f, 0.5f);
                Vector3 edge = target.TransformPoint(new Vector3(r.xMin, r.center.y, 0f));
                _goal = edge + new Vector3(_offset.x * worldScale, _offset.y * worldScale, 0f);
            }
            else if (_placement == Placement.RightOfTarget)
            {
                // Esquina superior izquierda del marcador sobre el borde derecho del botón, a la altura de su centro.
                _marker.pivot = new Vector2(0f, 1f);
                Vector3 edge = target.TransformPoint(new Vector3(r.xMax, r.center.y, 0f));
                _goal = edge + new Vector3(_offset.x * worldScale, _offset.y * worldScale, 0f);
            }
            else
            {
                bool alignRight = _placement == Placement.BelowTargetRight;
                float targetWidth = r.width * target.lossyScale.x / worldScale; // ancho del botón en px del canvas
                float width = targetWidth * _widthFactor;
                float aspect = _marker.sizeDelta.x > 0f ? _marker.sizeDelta.y / _marker.sizeDelta.x : 0.17f;
                float height = width * aspect;
                _marker.pivot = new Vector2(alignRight ? 1f : 0.5f, 1f);
                _marker.sizeDelta = new Vector2(width, height);
                Vector3 edge = target.TransformPoint(new Vector3(alignRight ? r.xMax : r.center.x, r.yMin, 0f));

                // BelowTargetRight: sube el sprite lo que mide el tramo de arriba de la línea (la línea, no el borde del sprite,
                // queda bajo la palabra) y lo corre a la derecha para que el gancho y la flecha queden junto a la palabra.
                float dx = _offset.x + (alignRight ? _rightOverhang * width : 0f);
                float dy = _offset.y + (alignRight ? _underlineTopFraction * height : 0f);
                _goal = edge + new Vector3(dx * worldScale, dy * worldScale, 0f);
            }

            if (snap || _followSeconds <= 0f)
            {
                _marker.position = _goal;
                _moving = false;
            }
            else
            {
                _moving = true;
            }
        }

        /// <summary>
        /// La marca llega a su posición actual desde un desplazamiento en px del canvas (p. ej. el cable del selector, que entra
        /// desde fuera de la pantalla). Usa un seguimiento más lento (seconds) solo para esta entrada.
        /// </summary>
        public void SlideIn(Vector2 fromOffsetPx, float seconds)
        {
            if (_marker == null) return;
            float worldScale = _marker.lossyScale.x > 0f ? _marker.lossyScale.x : 1f;
            _marker.position = _goal + new Vector3(fromOffsetPx.x * worldScale, fromOffsetPx.y * worldScale, 0f);
            _slideSeconds = Mathf.Max(0.01f, seconds);
            _moving = true;
        }

        /// <summary>Vuelve a calcular la posición sobre el último botón marcado (tras animaciones o cambios de layout).</summary>
        public void Refresh()
        {
            if (_current != null) MoveTo(_current, true);
        }

        private void Update()
        {
            if (!_moving) return;

            float follow = _slideSeconds > 0f ? _slideSeconds : _followSeconds;
            float k = 1f - Mathf.Exp(-Time.unscaledDeltaTime / (follow * 0.4f));
            Vector3 p = Vector3.Lerp(_marker.position, _goal, k);
            if ((p - _goal).sqrMagnitude < 0.25f)
            {
                p = _goal;
                _moving = false;
                _slideSeconds = 0f;
            }
            _marker.position = p;
        }
    }
}
