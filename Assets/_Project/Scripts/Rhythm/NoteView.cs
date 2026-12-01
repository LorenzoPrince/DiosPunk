using UnityEngine;

namespace DiosPunk.Rhythm
{
    /// <summary>
    /// Representación visual de una nota en pista. Reutilizada vía ObjectPool.
    /// Las notas alargadas (hold) dibujan además una cola placeholder: un trapecio (malla de 4 vértices) con el sprite del
    /// carril, semitransparente, que va de la cabeza al final de la nota siguiendo la perspectiva de la pista. La malla se
    /// crea una sola vez por instancia (Awake, durante el prewarm del pool) y por frame solo se reescriben 4 vértices de
    /// un array preasignado: sin garbage.
    /// </summary>
    public sealed class NoteView : MonoBehaviour
    {
        private static readonly int s_mainTex = Shader.PropertyToID("_MainTex");
        private static readonly int[] s_tailTriangles = { 0, 2, 1, 1, 2, 3 };

        [SerializeField] private SpriteRenderer _renderer;

        [Tooltip("Cuánto se oscurece el color del carril en las notas de debuff (0 = nada, 1 = negro).")]
        [SerializeField, Range(0f, 1f)] private float _debuffDarken = 0.5f;

        [Header("Cola de nota alargada (placeholder)")]
        [Tooltip("Ancho de la cola respecto del ancho de la nota.")]
        [SerializeField, Range(0.1f, 1f)] private float _tailWidth = 0.55f;
        [Tooltip("Opacidad de la cola mientras la nota se acerca.")]
        [SerializeField, Range(0f, 1f)] private float _tailAlpha = 0.45f;
        [Tooltip("Opacidad de la cola mientras se mantiene la tecla (se ilumina y se va consumiendo).")]
        [SerializeField, Range(0f, 1f)] private float _tailHeldAlpha = 0.85f;

        private Transform _transform;
        private Vector3 _baseScale = Vector3.one;
        private bool _hasArt;
        private float _perspectiveScale = 1f;

        // Cola
        private MeshRenderer _tailRenderer;
        private Mesh _tailMesh;
        private readonly Vector3[] _tailVerts = new Vector3[4];
        private readonly Vector2[] _tailUvs = new Vector2[4];
        private readonly Color32[] _tailColors = new Color32[4];
        private MaterialPropertyBlock _tailBlock;
        private Color _tailTint = Color.white;

        public int LaneIndex { get; private set; }
        public double TargetTime { get; private set; }
        /// <summary>Duración de la nota alargada en segundos (0 = nota simple).</summary>
        public double Duration { get; private set; }
        public double EndTime => TargetTime + Duration;
        public bool IsHold => Duration > 0.0;
        /// <summary>true mientras el jugador mantiene la tecla tras acertar la cabeza.</summary>
        public bool IsHolding { get; private set; }

        // Estado exclusivo del bot de depuración (RhythmDebugAutoPlayer). Se resetea en cada Init.
        [System.NonSerialized] public bool AutoPlanned;
        [System.NonSerialized] public bool AutoFired;
        [System.NonSerialized] public float AutoPlanMs;

        private void Awake() => EnsureInitialized();

        // Idempotente: también lo llama Init por si la nota se usa sin pasar por Awake (p. ej. previews en el editor).
        private void EnsureInitialized()
        {
            if (_transform != null) return;
            _transform = transform;
            if (_renderer == null) _renderer = GetComponent<SpriteRenderer>();
            CreateTail();
        }

        private void OnDestroy()
        {
            if (_tailMesh != null) Destroy(_tailMesh);
        }

        public void Init(int laneIndex, double targetTime, bool isDebuffNote, Color laneColor, double duration = 0.0)
        {
            EnsureInitialized();
            LaneIndex = laneIndex;
            TargetTime = targetTime;
            Duration = duration > 0.0 ? duration : 0.0;
            IsHolding = false;
            AutoPlanned = false;
            AutoFired = false;
            AutoPlanMs = 0f;
            _perspectiveScale = 1f;
            if (_renderer != null)
            {
                _renderer.color = isDebuffNote ? Color.Lerp(laneColor, Color.black, _debuffDarken) : laneColor;
            }

            // Placeholder: el sprite blanco se tiñe con el color del carril también en la cola.
            _tailTint = laneColor;
            RefreshTailSprite();
            if (_tailRenderer != null) _tailRenderer.enabled = IsHold;
        }

        /// <summary>
        /// Arte definitivo de la nota: reemplaza el sprite placeholder. Con arte el color de carril no se aplica como tinte
        /// (el sprite ya viene coloreado); las notas de debuff solo se oscurecen.
        /// </summary>
        public void SetArt(Sprite sprite, float baseScale, bool isDebuffNote)
        {
            if (_renderer == null || sprite == null) return;
            _hasArt = true;
            _renderer.sprite = sprite;
            _baseScale = new Vector3(baseScale, baseScale, 1f);
            _renderer.color = isDebuffNote ? Color.Lerp(Color.white, Color.black, _debuffDarken) : Color.white;

            _tailTint = Color.white; // el sprite del carril ya trae su color
            RefreshTailSprite();
        }

        public void SetPosition(float x, float y)
        {
            _transform.localPosition = new Vector3(x, y, 0f);
        }

        /// <summary>Posición con escala de perspectiva (solo con arte definitivo): la nota se achica hacia el fondo de la pista.</summary>
        public void SetPlacement(float x, float y, float perspectiveScale)
        {
            _perspectiveScale = perspectiveScale;
            _transform.localPosition = new Vector3(x, y, 0f);
            _transform.localScale = _hasArt
                ? new Vector3(_baseScale.x * perspectiveScale, _baseScale.y * perspectiveScale, 1f)
                : new Vector3(perspectiveScale, perspectiveScale, 1f);
        }

        /// <summary>Empieza / termina el mantenido: la cola se ilumina y la cabeza queda fija en la línea de impacto.</summary>
        public void SetHolding(bool holding)
        {
            if (IsHolding == holding) return;
            IsHolding = holding;
            ApplyTailColor();
        }

        /// <summary>
        /// Dibuja la cola desde la cabeza (posición actual) hasta el final de la nota, en coordenadas de la pista.
        /// endPerspectiveScale es la escala de perspectiva en el final (1 = tamaño en la línea de impacto): el ancho
        /// de la cola acompaña la convergencia de los carriles. Llamar después de SetPlacement / SetPosition.
        /// </summary>
        public void SetTail(float endX, float endY, float endPerspectiveScale)
        {
            if (_tailRenderer == null || !IsHold) return;

            Vector3 pos = _transform.localPosition;
            Vector3 scale = _transform.localScale;
            float sx = Mathf.Abs(scale.x) > 1e-5f ? scale.x : 1e-5f;
            float sy = Mathf.Abs(scale.y) > 1e-5f ? scale.y : 1e-5f;

            // Ancho en espacio local de la nota (la escala del transform lo convierte a pista).
            float spriteWidth = _renderer != null && _renderer.sprite != null ? _renderer.sprite.bounds.size.x : 1f;
            float headHalf = 0.5f * _tailWidth * spriteWidth;
            float endHalf = headHalf * (endPerspectiveScale / (_perspectiveScale > 1e-4f ? _perspectiveScale : 1e-4f));

            float ex = (endX - pos.x) / sx;
            float ey = (endY - pos.y) / sy;

            _tailVerts[0] = new Vector3(-headHalf, 0f, 0f);
            _tailVerts[1] = new Vector3(headHalf, 0f, 0f);
            _tailVerts[2] = new Vector3(ex - endHalf, ey, 0f);
            _tailVerts[3] = new Vector3(ex + endHalf, ey, 0f);
            _tailMesh.vertices = _tailVerts;
            _tailMesh.RecalculateBounds();
        }

        // ---------- Cola: creación y estilo ----------

        private void CreateTail()
        {
            var go = new GameObject("HoldTail");
            go.layer = gameObject.layer;
            go.transform.SetParent(_transform, false);
            var filter = go.AddComponent<MeshFilter>();
            _tailRenderer = go.AddComponent<MeshRenderer>();

            _tailMesh = new Mesh { name = "HoldTail" };
            _tailMesh.MarkDynamic();
            _tailMesh.vertices = _tailVerts;
            _tailMesh.uv = _tailUvs;
            _tailMesh.colors32 = _tailColors;
            _tailMesh.triangles = s_tailTriangles;
            filter.sharedMesh = _tailMesh;

            if (_renderer != null)
            {
                // Mismo material y capa que la cabeza (Sprite-Lit-Default de URP 2D), un orden por detrás.
                _tailRenderer.sharedMaterial = _renderer.sharedMaterial;
                _tailRenderer.sortingLayerID = _renderer.sortingLayerID;
                _tailRenderer.sortingOrder = _renderer.sortingOrder - 1;
            }
            _tailRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _tailRenderer.receiveShadows = false;
            _tailRenderer.enabled = false;
            _tailBlock = new MaterialPropertyBlock();
        }

        // Textura y UV del sprite del carril (sin sprite.uv, que aloca): rectángulo del sprite dentro de su textura.
        private void RefreshTailSprite()
        {
            if (_tailRenderer == null || _renderer == null || _renderer.sprite == null) return;

            Sprite sprite = _renderer.sprite;
            Texture2D tex = sprite.texture;
            Rect r = sprite.textureRect;
            float u0 = r.xMin / tex.width, u1 = r.xMax / tex.width;
            float v0 = r.yMin / tex.height, v1 = r.yMax / tex.height;
            // Se usa la franja central del sprite (sin los bordes) para que la cola sea un color parejo.
            float um = (u0 + u1) * 0.5f, vm = (v0 + v1) * 0.5f;
            float du = (u1 - u0) * 0.3f, dv = (v1 - v0) * 0.15f;
            _tailUvs[0] = new Vector2(um - du, vm - dv);
            _tailUvs[1] = new Vector2(um + du, vm - dv);
            _tailUvs[2] = new Vector2(um - du, vm + dv);
            _tailUvs[3] = new Vector2(um + du, vm + dv);
            _tailMesh.uv = _tailUvs;

            _tailRenderer.GetPropertyBlock(_tailBlock);
            _tailBlock.SetTexture(s_mainTex, tex);
            _tailRenderer.SetPropertyBlock(_tailBlock);
            ApplyTailColor();
        }

        private void ApplyTailColor()
        {
            if (_tailMesh == null) return;
            Color c = _tailTint;
            if (IsHolding) c = Color.Lerp(c, Color.white, 0.25f); // "se ilumina" mientras se mantiene
            c.a = IsHolding ? _tailHeldAlpha : _tailAlpha;
            Color32 c32 = c;
            for (int i = 0; i < 4; i++) _tailColors[i] = c32;
            _tailMesh.colors32 = _tailColors;
        }
    }
}
