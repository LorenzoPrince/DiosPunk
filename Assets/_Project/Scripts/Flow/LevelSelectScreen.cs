using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DiosPunk.Flow
{
    /// <summary>
    /// Selector de niveles 1 a 5. Dos presentaciones:
    ///  - Placeholder (sin arte): una grilla de botones; los bloqueados quedan no interactuables.
    ///  - Con arte (ADR-053): sobre la hoja dibujada, cada nivel es una zona de clic. Un nivel bloqueado muestra su garabato con
    ///    la A tachada del arte y un clic solo hace sonar el efecto de error (LockedLevelFeedback). Un nivel desbloqueado tapa
    ///    su garabato con una silueta del color del papel y escribe su título ("2. El ensayo"), en negro y rojo al pasar el
    ///    mouse o seleccionarlo (lo hace el Button con su ColorTint). El nivel 1 conserva el rótulo rojo dibujado.
    /// Todo se actualiza al refrescar (evento), nunca por frame.
    /// </summary>
    public sealed class LevelSelectScreen : MonoBehaviour
    {
        [SerializeField] private Button[] _levelButtons = Array.Empty<Button>();
        [SerializeField] private TMP_Text[] _levelLabels = Array.Empty<TMP_Text>();
        [SerializeField] private Button _back;

        [Header("Presentación con arte (opcional)")]
        [Tooltip("Zona de clic de cada nivel (el cable apunta a su borde derecho).")]
        [SerializeField] private RectTransform[] _hotspots = Array.Empty<RectTransform>();
        [Tooltip("Silueta del garabato en el color del papel: tapa el rótulo bloqueado cuando el nivel se desbloquea (nivel 1: vacío).")]
        [SerializeField] private Image[] _covers = Array.Empty<Image>();
        [Tooltip("Sonido de error al hacer clic en un nivel bloqueado.")]
        [SerializeField] private LockedLevelFeedback[] _lockedFeedback = Array.Empty<LockedLevelFeedback>();
        [Tooltip("Espacio extra de la zona de clic más allá del texto (px): el margen izquierdo del rótulo más un poco a la derecha, " +
                 "para que el cable se enchufe donde termina la palabra.")]
        [SerializeField, Min(0f)] private float _textPadding = 18f;

        private float[] _baseWidths = Array.Empty<float>();

        /// <summary>Índice base 0.</summary>
        public event Action<int> LevelChosen;
        public event Action BackRequested;

        private bool ArtMode => _hotspots.Length > 0;

        private void Awake()
        {
            for (int i = 0; i < _levelButtons.Length; i++)
            {
                int index = i;
                _levelButtons[i].onClick.AddListener(() => LevelChosen?.Invoke(index));
            }
            _back.onClick.AddListener(() => BackRequested?.Invoke());

            _baseWidths = new float[_hotspots.Length];
            for (int i = 0; i < _hotspots.Length; i++)
            {
                if (_hotspots[i] != null) _baseWidths[i] = _hotspots[i].sizeDelta.x;
            }
        }

        public void Refresh(LevelData[] levels, int unlockedCount)
        {
            bool art = ArtMode;
            for (int i = 0; i < _levelButtons.Length; i++)
            {
                bool exists = i < levels.Length && levels[i] != null;
                bool unlocked = exists && i < unlockedCount;

                _levelButtons[i].interactable = unlocked;

                if (!art)
                {
                    if (i < _levelLabels.Length)
                    {
                        _levelLabels[i].text = unlocked
                            ? "NIVEL " + (i + 1) + "\n" + levels[i].Title.Replace(" - ", "\n")
                            : "NIVEL " + (i + 1) + "\nBloqueado";
                    }
                    continue;
                }

                if (i < _covers.Length && _covers[i] != null) _covers[i].enabled = unlocked;
                if (i < _lockedFeedback.Length && _lockedFeedback[i] != null) _lockedFeedback[i].enabled = !unlocked;

                TMP_Text label = i < _levelLabels.Length ? _levelLabels[i] : null;
                if (label == null) continue; // nivel 1: usa el rótulo rojo dibujado en la hoja

                label.gameObject.SetActive(unlocked);
                if (!unlocked || !exists) continue;

                label.text = FormatRow(i, levels[i].Title);
                label.ForceMeshUpdate();
                if (i < _hotspots.Length && _hotspots[i] != null)
                {
                    // La zona de clic abraza el texto: el cable se enchufa donde termina la palabra.
                    float width = Mathf.Min(_baseWidths[i], label.preferredWidth + _textPadding);
                    _hotspots[i].sizeDelta = new Vector2(width, _hotspots[i].sizeDelta.y);
                }
            }
        }

        /// <summary>"Nivel 2 - El ensayo" → "2. El ensayo".</summary>
        private static string FormatRow(int index, string title)
        {
            int dash = title.IndexOf(" - ", StringComparison.Ordinal);
            string name = dash >= 0 ? title.Substring(dash + 3) : title;
            return (index + 1) + ". " + name;
        }
    }
}
