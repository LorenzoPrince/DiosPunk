using DiosPunk.Rhythm;
using UnityEngine;
using UnityEngine.EventSystems;

namespace DiosPunk.Flow
{
    /// <summary>
    /// Se agrega a la zona de clic de un nivel del selector. Mientras está habilitado (nivel bloqueado) un clic solo hace sonar
    /// el efecto de error y no inicia nada. Un Button no interactable no recibe onClick, pero la zona sí recibe el evento del
    /// puntero. LevelSelectScreen lo habilita o deshabilita al refrescar los niveles. Solo reacciona a eventos: sin Update.
    /// </summary>
    public sealed class LockedLevelFeedback : MonoBehaviour, IPointerClickHandler
    {
        [Tooltip("Volumen del efecto de error (no hay un SFX de bloqueo propio todavía: se usa el de fallo, más bajo).")]
        [SerializeField, Range(0.1f, 1f)] private float _volume = 0.6f;

        public void OnPointerClick(PointerEventData eventData)
        {
            if (UiInputGuard.IsBlocked(this)) return; // pantalla tapada o en transición: no suena
            SoundEffectManager.Play(SfxId.Miss, _volume);
        }
    }
}
