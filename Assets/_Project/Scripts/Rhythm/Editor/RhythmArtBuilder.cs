using System;
using System.IO;
using DiosPunk.Flow;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace DiosPunk.Rhythm.Editor
{
    /// <summary>
    /// Integra el arte definitivo de Assets/_Project/Imports/Art: configura el Texture Importer de los sprites, crea el
    /// StageTheme del Nivel 1 (peatonal) con la geometría medida sobre el dibujo y arma el menú principal y la pantalla de
    /// pausa con el arte. Todo es idempotente y lo ejecuta DiosPunk/Scenes/Build MainMenu + Gameplay: regenerar las escenas
    /// no pierde las referencias. Si falta algún archivo, esa pantalla cae a los placeholders.
    /// </summary>
    public static partial class RhythmTestSetupBuilder
    {
        private const string ArtImportDir = "Assets/_Project/Imports/Art";
        private const string StageDir = "Assets/_Project/Resources/Stages";
        private const string Stage01Name = "Stage_01_Peatonal";

        // Subcarpetas que NO son assets del juego: guías de proporciones y placeholders del selector de niveles.
        private static readonly string[] s_artSkip = { "Guías de proporciones", "MENU_JUGAR (PLACEHOLDERS)" };

        private static Sprite Art(string relativePath) => AssetDatabase.LoadAssetAtPath<Sprite>(ArtImportDir + "/" + relativePath);

        // ---------------- Importer ----------------

        /// <summary>
        /// Sprites de UI / 2D: Sprite (2D and UI), filtro Bilinear, sin mipmaps, Mesh Type Full Rect y PPU 100. Las texturas
        /// grandes (fondos e ilustraciones) se comprimen en alta calidad; las chicas (botones, notas) quedan sin comprimir
        /// para no ensuciar los trazos.
        /// </summary>
        private static int ConfigureArtImports()
        {
            if (!Directory.Exists(ArtImportDir)) return 0;

            int changed = 0;
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { ArtImportDir });
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (IsSkippedArt(path)) continue;

                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null) continue;

                var settings = new TextureImporterSettings();
                importer.ReadTextureSettings(settings);

                bool large = false;
                importer.GetSourceTextureWidthAndHeight(out int w, out int h);
                large = Mathf.Max(w, h) >= 1024;
                TextureImporterCompression compression = large ? TextureImporterCompression.CompressedHQ : TextureImporterCompression.Uncompressed;

                bool ok = importer.textureType == TextureImporterType.Sprite
                          && importer.spriteImportMode == SpriteImportMode.Single
                          && importer.filterMode == FilterMode.Bilinear
                          && !importer.mipmapEnabled
                          && importer.wrapMode == TextureWrapMode.Clamp
                          && importer.alphaIsTransparency
                          && Mathf.Approximately(importer.spritePixelsPerUnit, 100f)
                          && importer.textureCompression == compression
                          && importer.maxTextureSize >= 2048
                          && settings.spriteMeshType == SpriteMeshType.FullRect;
                if (ok) continue;

                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = 100f;
                importer.filterMode = FilterMode.Bilinear;
                importer.mipmapEnabled = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.alphaIsTransparency = true;
                importer.textureCompression = compression;
                importer.maxTextureSize = 2048;
                importer.ReadTextureSettings(settings);
                settings.spriteMeshType = SpriteMeshType.FullRect;
                importer.SetTextureSettings(settings);
                importer.SaveAndReimport();
                changed++;
            }
            return changed;
        }

        private static bool IsSkippedArt(string path)
        {
            for (int i = 0; i < s_artSkip.Length; i++)
            {
                if (path.IndexOf(s_artSkip[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        // ---------------- StageTheme del Nivel 1 ----------------

        // Medidas sobre Highway.png (1047 x 709 px): rectas de los centros de carril x(y) = c + s*y (px del dibujo).
        private static readonly float[] s_laneC = { 443.71f, 471.79f, 510.94f, 534.85f };
        private static readonly float[] s_laneS = { -0.4762f, -0.1369f, 0.1999f, 0.5855f };

        // Pista del Nivel 1 más compacta: −13 % (ADR-049) y −22 % adicional (ADR-050) = 0,87 × 0,78 ≈ 0,679
        // (artScale ≈ 0,94) para dejar aire bajo el HUD y a los costados para el escenario y los NPC.
        private const float Stage01Compact = 0.87f * 0.78f;

        private static StageTheme CreateStage01()
        {
            Sprite background = Art("PrimerNivel_Peatonal/Background.png");
            Sprite highway = Art("PrimerNivel_Peatonal/Highway.png");
            if (background == null || highway == null) return null;

            Directory.CreateDirectory(StageDir);
            string path = StageDir + "/" + Stage01Name + ".asset";
            var theme = AssetDatabase.LoadAssetAtPath<StageTheme>(path);
            if (theme == null)
            {
                theme = ScriptableObject.CreateInstance<StageTheme>();
                AssetDatabase.CreateAsset(theme, path);
            }

            // Geometría: 1 px del dibujo = 0,0138 u × Stage01Compact (artScale 1,38 × 0,679 ≈ 0,94 con PPU 100). Los
            // receptáculos están en y = 590 px y el extremo lejano de los carriles en y = 45 px; el eje X de mundo 0 cae en
            // x = 516 px (promedio de los carriles). La compactación se hace alrededor de la línea de impacto (hitY fijo):
            // pista, receptáculos, notas y rótulos se achican juntos y los carriles siguen alineados con el dibujo.
            const float f = 0.0138f * Stage01Compact;
            const float hitY = -3.5f;
            const float xOrigin = 516f;
            const float yHitPx = 590f, yTopPx = 45f;
            const float highwayCenterXpx = 523.5f, highwayCenterYpx = 354.5f;

            var bottom = new float[4];
            var top = new float[4];
            for (int i = 0; i < 4; i++)
            {
                bottom[i] = (s_laneC[i] + s_laneS[i] * yHitPx - xOrigin) * f;
                top[i] = (s_laneC[i] + s_laneS[i] * yTopPx - xOrigin) * f;
            }
            float spawnY = hitY + (yHitPx - yTopPx) * f;
            // Conserva el tiempo de anticipación del escenario placeholder (9,5 u a 8 u/s = 1,19 s).
            float noteSpeed = (spawnY - hitY) / (9.5f / 8f);

            var so = new SerializedObject(theme);
            so.FindProperty("_background").objectReferenceValue = background;
            so.FindProperty("_highway").objectReferenceValue = highway;
            so.FindProperty("_highwayPosition").vector2Value =
                new Vector2((highwayCenterXpx - xOrigin) * f, hitY + (yHitPx - highwayCenterYpx) * f);

            // Carriles: 0 rojo, 1 amarillo, 2 verde, 3 azul.
            string[] colors = { "Roja", "Amarilla", "Verde", "Azul" };
            string[] receptacleColors = { "rojo", "amarillo", "verde", "azul" };
            SetSpriteArray(so.FindProperty("_notes"), i => Art("PrimerNivel_Peatonal/Nota_" + colors[i] + ".png"), 4);
            SetSpriteArray(so.FindProperty("_receptacles"), i => Art("PrimerNivel_Peatonal/Receptaculo_" + receptacleColors[i] + ".png"), 4);
            SetFloatArray(so.FindProperty("_laneBottomX"), bottom);
            SetFloatArray(so.FindProperty("_laneTopX"), top);

            so.FindProperty("_artScale").floatValue = f * 100f;
            so.FindProperty("_hitLineY").floatValue = hitY;
            so.FindProperty("_spawnY").floatValue = spawnY;
            so.FindProperty("_noteSpeed").floatValue = noteSpeed;
            // Escala lejana coherente con la convergencia de los carriles del dibujo (1 / relación de profundidad), la misma
            // que usa la proyección cónica; _perspectiveStrength 1 = perspectiva real (ADR-050).
            float depthRatio = (bottom[3] - bottom[0]) / (top[3] - top[0]);
            so.FindProperty("_noteTopScale").floatValue = Mathf.Clamp(1f / depthRatio, 0.1f, 1f);
            // 0,75 (ADR-050): mezcla 75 % cónica / 25 % lineal; mantiene la perspectiva y hace más legible el tramo final.
            so.FindProperty("_perspectiveStrength").floatValue = 0.75f;
            so.FindProperty("_keyLabelOffsetY").floatValue = 0f; // rótulo centrado sobre el receptáculo

            SetSpriteArray(so.FindProperty("_perfect"), i => Art("PrimerNivel_Peatonal/Perfect_" + (i + 1) + ".png"), 2);
            SetSpriteArray(so.FindProperty("_good"), i => Art("PrimerNivel_Peatonal/Good_" + (i + 1) + ".png"), 2);
            SetSpriteArray(so.FindProperty("_miss"), i => Art("PrimerNivel_Peatonal/Miss_" + (i + 1) + ".png"), 2);
            so.FindProperty("_scorePanel").objectReferenceValue = Art("PrimerNivel_Peatonal/Puntaje+combo.png");
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(theme);
            AssetDatabase.SaveAssetIfDirty(theme);
            Debug.Log("[Art] StageTheme " + Stage01Name + ": spawnY " + spawnY.ToString("F2") + ", noteSpeed " + noteSpeed.ToString("F2") +
                      ", carriles abajo X " + string.Join("/", Array.ConvertAll(bottom, v => v.ToString("F2"))) +
                      ", arriba X " + string.Join("/", Array.ConvertAll(top, v => v.ToString("F2"))) + ".");
            return theme;
        }

        private static void SetSpriteArray(SerializedProperty array, Func<int, Sprite> source, int count)
        {
            array.arraySize = count;
            for (int i = 0; i < count; i++) array.GetArrayElementAtIndex(i).objectReferenceValue = source(i);
        }

        private static void SetFloatArray(SerializedProperty array, float[] values)
        {
            array.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) array.GetArrayElementAtIndex(i).floatValue = values[i];
        }

        // ---------------- Helpers de botones con arte ----------------

        /// <summary>Botón cuyo texto viene dibujado en el sprite: imagen Simple a tamaño nativo × scale, con Raycast Target.</summary>
        private static Button CreateArtButton(Transform parent, string name, Sprite sprite, Vector2 anchor, Vector2 position, float scale)
        {
            Vector2 size = sprite.rect.size * scale;
            Image image = FindOrCreateImage(parent, name, sprite, Color.white, anchor, Center, position, size, Image.Type.Simple);
            image.raycastTarget = true; // los botones sí reciben clics
            image.preserveAspect = true;

            var button = GetOrAdd<Button>(image.gameObject);
            button.targetGraphic = image;
            button.transition = Selectable.Transition.ColorTint;
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(0.93f, 0.93f, 0.93f, 1f); // la marca de selección ya indica el foco
            colors.selectedColor = Color.white;
            colors.pressedColor = new Color(0.75f, 0.75f, 0.75f, 1f);
            colors.disabledColor = new Color(0.45f, 0.45f, 0.45f, 0.8f);
            button.colors = colors;
            return button;
        }

        private static void SetIntroStep(SerializedProperty step, RectTransform rect, CanvasGroup group, float delay, float duration,
            Vector2 offset, float startScale)
        {
            step.FindPropertyRelative("rect").objectReferenceValue = rect;
            step.FindPropertyRelative("group").objectReferenceValue = group;
            step.FindPropertyRelative("delay").floatValue = delay;
            step.FindPropertyRelative("duration").floatValue = duration;
            step.FindPropertyRelative("offset").vector2Value = offset;
            step.FindPropertyRelative("startScale").floatValue = startScale;
        }

        private static void AddMarkerTarget(Button button, SelectionMarker marker)
        {
            var target = GetOrAdd<SelectionMarkerTarget>(button.gameObject);
            SetRefs(target, ("_marker", marker));
        }

        // ---------------- Menú principal con arte ----------------

        private static bool MenuArtAvailable()
        {
            return Art("Menu_Principal/Background.png") != null && Art("Menu_Principal/DiosPunk_Ilustracion.png") != null
                   && Art("Menu_Principal/Título_Logo.png") != null && Art("Menu_Principal/Boton_Jugar.png") != null
                   && Art("Menu_Principal/Boton_Opciones.png") != null && Art("Menu_Principal/Boton_Creditos.png") != null
                   && Art("Menu_Principal/Boton_Salir.png") != null && Art("Menu_Principal/Hover_Selección.png") != null;
        }

        /// <summary>
        /// Composición del boceto (MenuPrincipal_Thumbnail, 1920 x 1090): fondo, ilustración a la derecha, banner del logo
        /// arriba y los 4 botones de papel a la izquierda con el cable que marca la opción enfocada. "PARTIDA NUEVA" no tiene
        /// arte: queda como enlace de texto abajo a la derecha. Los botones llevan Raycast Target.
        /// </summary>
        private static MainMenuScreen BuildMainMenuWithArt(RectTransform root, Sprite panel, Sprite white)
        {
            Vector2 topLeft = new Vector2(0f, 1f);
            const float yFix = 1080f / 1090f; // el arte se diseñó a 1090 px de alto

            Image bg = FindOrCreateImage(root, "ArtBackground", Art("Menu_Principal/Background.png"), Color.white, Center, Center,
                Vector2.zero, Vector2.zero, Image.Type.Simple);
            Stretch(bg.rectTransform);

            // Capas que se deslizan en el paneo hacia el selector de niveles (ADR-053). Son contenedores a pantalla completa
            // (sin offsets), así que sus hijos conservan exactamente los anclajes y posiciones de antes y la entrada en cascada
            // (MenuIntroAnimator) sigue animando cada elemento por separado.
            RectTransform logoPan = CreateStretchLayer(root, "LogoPan");             // banner del logo (detrás de la ilustración)
            RectTransform illustrationPan = CreateStretchLayer(root, "IllustrationPan");
            RectTransform foreground = CreateStretchLayer(root, "Foreground");        // cable, botones y PARTIDA NUEVA
            GetOrAdd<CanvasGroup>(foreground.gameObject);                              // bloquea la entrada cuando el menú no está activo

            // La ilustración ANCHA de Menu_Niveles (1702 px) es la del menú (1327 px) con el mástil de la guitarra: una sola imagen
            // sirve para las dos pantallas y el paneo la desliza sin cortes. Con su borde izquierdo en x = 593 (= 1920 − 1327) la
            // parte que sobra queda fuera de pantalla y el menú se ve exactamente igual que antes.
            Sprite illustration = Art("Menu_Niveles/DiosPunk_Ilustracion.png") ?? Art("Menu_Principal/DiosPunk_Ilustracion.png");
            Image illustrationImage = FindOrCreateImage(illustrationPan, "ArtIllustration", illustration, Color.white, Vector2.zero, Vector2.zero,
                new Vector2(MenuIllustrationLeftX, 0f), illustration.rect.size, Image.Type.Simple);

            Image logo = FindOrCreateImage(logoPan, "ArtLogo", Art("Menu_Principal/Título_Logo.png"), Color.white, new Vector2(0.5f, 1f),
                new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 413f), Image.Type.Simple);
            logo.rectTransform.anchorMin = new Vector2(0f, 1f);
            logo.rectTransform.anchorMax = new Vector2(1f, 1f);
            logo.rectTransform.sizeDelta = new Vector2(0f, 413f);

            // Orden de capas (de atrás hacia adelante): fondo → banner del logo → ilustración → cable y botones. El papel
            // rasgado del banner cruza la cabeza del guitarrista: la ilustración va encima (como en el boceto) y el texto
            // "DIOS PUNK" no se pisa porque queda a la izquierda de la ilustración (ADR-049). Se fija explícitamente porque los
            // objetos ya existentes en la escena conservan su orden al regenerar.
            bg.transform.SetSiblingIndex(0);
            logoPan.SetSiblingIndex(1);
            illustrationPan.SetSiblingIndex(2);
            foreground.SetSiblingIndex(3);

            // Cable de selección (Hover_Selección): se dibuja antes que los botones para quedar detrás.
            Sprite cableSprite = Art("Menu_Principal/Hover_Selección.png");
            Image cable = FindOrCreateImage(foreground, "SelectionCable", cableSprite, Color.white, topLeft, new Vector2(1f, 0.5f),
                Vector2.zero, cableSprite.rect.size, Image.Type.Simple);
            var marker = GetOrAdd<SelectionMarker>(cable.gameObject);

            // Posiciones (centro de cada botón) tomadas del boceto, en px desde la esquina superior izquierda.
            Button play = CreateArtButton(foreground, "PlayButton", Art("Menu_Principal/Boton_Jugar.png"), topLeft, new Vector2(402f, -442f * yFix), 1f);
            Button options = CreateArtButton(foreground, "OptionsButton", Art("Menu_Principal/Boton_Opciones.png"), topLeft, new Vector2(288f, -605f * yFix), 1f);
            Button credits = CreateArtButton(foreground, "CreditsButton", Art("Menu_Principal/Boton_Creditos.png"), topLeft, new Vector2(370f, -785f * yFix), 1f);
            Button quit = CreateArtButton(foreground, "QuitButton", Art("Menu_Principal/Boton_Salir.png"), topLeft, new Vector2(264f, -957f * yFix), 1f);

            // El texto "JUGAR" viene dibujado: la etiqueta de código (CONTINUAR / JUGAR) queda oculta pero referenciada.
            TMP_Text playLabel = FindOrCreateText(play.transform, "Label", "JUGAR", 10f, TextAlignmentOptions.Center, Center, Center,
                Vector2.zero, Vector2.zero, Color.clear);
            playLabel.enabled = false;

            SetRefs(marker, ("_marker", cable.rectTransform), ("_defaultTarget", (RectTransform)play.transform));
            var markerSo = new SerializedObject(marker);
            markerSo.FindProperty("_placement").enumValueIndex = (int)SelectionMarker.Placement.LeftOfTarget;
            markerSo.FindProperty("_offset").vector2Value = new Vector2(8f, -55f); // el enchufe del cable queda a la altura del texto
            markerSo.ApplyModifiedPropertiesWithoutUndo();
            AddMarkerTarget(play, marker);
            AddMarkerTarget(options, marker);
            AddMarkerTarget(credits, marker);
            AddMarkerTarget(quit, marker);

            // PARTIDA NUEVA: sin arte propio, enlace de texto sobre la ilustración (esquina inferior derecha). UBICACIÓN
            // PROVISIONAL hasta que Arte dibuje su botón; el cable de selección también lo marca.
            Image newGameHit = FindOrCreateImage(foreground, "NewGameButton", null, Color.clear, new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-40f, 40f), new Vector2(330f, 64f), Image.Type.Simple);
            newGameHit.raycastTarget = true;
            TMP_Text newGameLabel = FindOrCreateText(newGameHit.transform, "Label", "PARTIDA NUEVA", 36f, TextAlignmentOptions.Right,
                Center, Center, Vector2.zero, new Vector2(330f, 64f), Color.white);
            newGameLabel.fontStyle = FontStyles.Bold;
            newGameLabel.textWrappingMode = TextWrappingModes.NoWrap; // una sola línea
            newGameLabel.overflowMode = TextOverflowModes.Overflow;
            var newGame = GetOrAdd<Button>(newGameHit.gameObject);
            newGame.targetGraphic = newGameLabel;
            newGame.transition = Selectable.Transition.ColorTint;
            ColorBlock ngColors = newGame.colors;
            ngColors.normalColor = Color.white;
            ngColors.highlightedColor = new Color(1f, 0.85f, 0.1f, 1f);
            ngColors.selectedColor = new Color(1f, 0.85f, 0.1f, 1f);
            ngColors.pressedColor = new Color(0.8f, 0.65f, 0.05f, 1f);
            newGame.colors = ngColors;
            AddMarkerTarget(newGame, marker);

            // Entrada en cascada (orden de Animación_ux.mp4): fondo, ilustración, logo, botones y cable.
            var rootGroup = GetOrAdd<CanvasGroup>(root.gameObject);
            var bgGroup = GetOrAdd<CanvasGroup>(bg.gameObject);
            var illusGroup = GetOrAdd<CanvasGroup>(illustrationImage.gameObject);
            var logoGroup = GetOrAdd<CanvasGroup>(logo.gameObject);
            var cableGroup = GetOrAdd<CanvasGroup>(cable.gameObject);
            var playGroup = GetOrAdd<CanvasGroup>(play.gameObject);
            var optionsGroup = GetOrAdd<CanvasGroup>(options.gameObject);
            var creditsGroup = GetOrAdd<CanvasGroup>(credits.gameObject);
            var quitGroup = GetOrAdd<CanvasGroup>(quit.gameObject);
            var newGameGroup = GetOrAdd<CanvasGroup>(newGameHit.gameObject);

            var intro = GetOrAdd<MenuIntroAnimator>(root.gameObject);
            var introSo = new SerializedObject(intro);
            SerializedProperty steps = introSo.FindProperty("_steps");
            steps.arraySize = 10;
            // rect, group, delay, duration, offset (px desde donde entra), escala inicial
            SetIntroStep(steps.GetArrayElementAtIndex(0), bg.rectTransform, bgGroup, 0.00f, 0.30f, Vector2.zero, 1.04f);
            SetIntroStep(steps.GetArrayElementAtIndex(1), illustrationImage.rectTransform, illusGroup, 0.20f, 0.45f, new Vector2(140f, 0f), 1f);
            SetIntroStep(steps.GetArrayElementAtIndex(2), logo.rectTransform, logoGroup, 0.50f, 0.40f, new Vector2(0f, 90f), 1f);
            SetIntroStep(steps.GetArrayElementAtIndex(3), (RectTransform)play.transform, playGroup, 0.80f, 0.30f, new Vector2(-160f, 0f), 1f);
            SetIntroStep(steps.GetArrayElementAtIndex(4), (RectTransform)options.transform, optionsGroup, 0.90f, 0.30f, new Vector2(-160f, 0f), 1f);
            SetIntroStep(steps.GetArrayElementAtIndex(5), (RectTransform)credits.transform, creditsGroup, 1.00f, 0.30f, new Vector2(-160f, 0f), 1f);
            SetIntroStep(steps.GetArrayElementAtIndex(6), (RectTransform)quit.transform, quitGroup, 1.10f, 0.30f, new Vector2(-160f, 0f), 1f);
            SetIntroStep(steps.GetArrayElementAtIndex(7), (RectTransform)newGame.transform, newGameGroup, 1.20f, 0.30f, new Vector2(0f, -60f), 1f);
            SetIntroStep(steps.GetArrayElementAtIndex(8), cable.rectTransform, cableGroup, 1.40f, 0.25f, Vector2.zero, 1f);
            steps.arraySize = 9;
            introSo.FindProperty("_inputGate").objectReferenceValue = rootGroup;
            introSo.FindProperty("_marker").objectReferenceValue = marker;
            introSo.ApplyModifiedPropertiesWithoutUndo();

            // Confirmación antes de reemplazar un progreso existente (se muestra por script).
            RectTransform confirm = CreateScreenRoot(root, "ConfirmPanel", new Color(0f, 0f, 0f, 0.8f), white);
            confirm.GetComponent<Image>().raycastTarget = true; // bloquea los botones de atrás mientras está abierto
            Image confirmPaper = FindOrCreateImage(confirm, "Paper", panel, Color.white, Center, Center,
                Vector2.zero, new Vector2(1000f, 480f), Image.Type.Sliced);
            FindOrCreateText(confirmPaper.rectTransform, "Message",
                "Ya hay una partida guardada.\nEmpezar una nueva reemplaza tu progreso.\n\nContinuar?",
                44f, TextAlignmentOptions.Center, Center, Center, new Vector2(0f, 90f), new Vector2(900f, 260f), Color.black);
            Button yes = CreateButton(confirmPaper.rectTransform, "YesButton", "SI, EMPEZAR", new Vector2(-250f, -170f), new Vector2(400f, 90f), panel);
            Button no = CreateButton(confirmPaper.rectTransform, "NoButton", "CANCELAR", new Vector2(250f, -170f), new Vector2(400f, 90f), panel);
            confirm.gameObject.SetActive(false);

            var screen = GetOrAdd<MainMenuScreen>(root.gameObject);
            SetRefs(screen, ("_play", play), ("_playLabel", playLabel), ("_newGame", newGame), ("_options", options),
                ("_credits", credits), ("_quit", quit), ("_confirmPanel", confirm.gameObject),
                ("_confirmYes", yes), ("_confirmNo", no));
            return screen;
        }

        // ---------------- Selector de niveles con arte (ADR-053) ----------------

        // Borde izquierdo de la ilustración ancha cuando se ve el menú (1920 − 1327) y cuando se ve el selector (medido sobre el
        // boceto: la punta del mástil queda en x = 1135 y la imagen mide 1702 → borde izquierdo en −555). Diferencia = el paneo.
        private const float MenuIllustrationLeftX = 593f;
        private const float LevelIllustrationLeftX = -555f;

        // Todo medido sobre "Thumbnail placeholders.png" (1920 × 1090) y por correlación contra Lista_Niveles.png (585 × 769):
        // la hoja está a escala 1 con su esquina superior izquierda en (1137, 161).
        private static readonly Vector2 SheetTopLeft = new Vector2(1137f, 161f);
        private static readonly Vector2 CartelOffsetInSheet = new Vector2(244f, 84f);   // esquina sup. izq. del cartel respecto de la hoja (y + = arriba)
        private static readonly Vector2 VolverTopLeftInSheet = new Vector2(262f, 654f);

        // Zona de clic de cada nivel dentro de la hoja (esquina sup. izq. y tamaño en px de la hoja). Es la caja de la tinta de su
        // rótulo, recortada donde dos filas se solapan unos px (nivel 2 y 3).
        private static readonly Rect[] RowHotspots =
        {
            new Rect(55f, 128f, 457f, 79f),
            new Rect(41f, 239f, 456f, 74f),
            new Rect(45f, 313f, 470f, 87f),
            new Rect(39f, 418f, 503f, 94f),
            new Rect(29f, 513f, 492f, 107f)
        };

        // Esquina superior izquierda de cada sprite de rótulo dentro de la hoja (la A tachada va incluida en los de bloqueados).
        private static readonly Vector2[] RowSpriteTopLeft =
        {
            new Vector2(51f, 128f), new Vector2(29f, 235f), new Vector2(29f, 307f), new Vector2(29f, 415f), new Vector2(29f, 511f)
        };

        private static readonly string[] RowSpriteFiles =
        {
            "Lvl_1_Placeholder.png", "Lvl_2_Bloqueado_Placeholder.png", "Lvl_3_Bloqueado_Placeholder.png",
            "Lvl_4_Bloqueado_Placeholder.png", "Lvl_5_Bloqueado_Placeholder.png"
        };

        private static bool LevelSelectArtAvailable()
        {
            if (!MenuArtAvailable()) return false;
            string[] needed = { "DiosPunk_Ilustracion.png", "Lista_Niveles.png", "Cartel_Niveles.png", "Hover_Seleccion.png", "Botón_Volver.png" };
            for (int i = 0; i < needed.Length; i++)
            {
                if (Art("Menu_Niveles/" + needed[i]) == null) return false;
            }
            for (int i = 0; i < RowSpriteFiles.Length; i++)
            {
                if (Art("Menu_Niveles/" + RowSpriteFiles[i]) == null) return false;
            }
            return true;
        }

        /// <summary>Contenedor a pantalla completa (sin offsets) bajo un padre: sus hijos conservan los anclajes del padre.</summary>
        private static RectTransform CreateStretchLayer(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            Stretch(rt);
            return rt;
        }

        /// <summary>
        /// Selector de niveles sobre el boceto de Menu_Niveles: la hoja de libreta con la cinta "NIVELES" a la derecha (la
        /// ilustración del guitarrista y el fondo son los del menú, que se deslizan con el paneo). Cada nivel es una zona de clic
        /// con su rótulo; los bloqueados dejan ver el garabato con la A tachada. Los desbloqueados (2 a 5) tapan el garabato con
        /// su silueta del color del papel (Cover) y escriben su título. El cable jack (RightOfTarget) apunta al nivel activo y
        /// VOLVER lleva su propia marca roja. Todo cuelga de "LevelLayer", la capa que entra desde la derecha.
        /// </summary>
        private static LevelSelectScreen BuildLevelSelectWithArt(RectTransform root)
        {
            const float yFix = 1080f / 1090f; // el arte se diseñó a 1090 px de alto (igual que el menú principal)
            Vector2 topLeft = new Vector2(0f, 1f);

            // El fondo del selector es transparente: debajo se ven el fondo y la ilustración del menú.
            if (root.TryGetComponent(out Image rootImage)) rootImage.enabled = false;

            RectTransform layer = CreateStretchLayer(root, "LevelLayer");
            layer.anchoredPosition = new Vector2(800f, 0f); // oculto a la derecha: el menú es el estado inicial
            var layerGroup = GetOrAdd<CanvasGroup>(layer.gameObject);
            layerGroup.interactable = false;
            layerGroup.blocksRaycasts = false;

            // ---- Hoja
            Sprite sheetSprite = Art("Menu_Niveles/Lista_Niveles.png");
            Image sheet = FindOrCreateImage(layer, "Sheet", sheetSprite, Color.white, topLeft, topLeft,
                new Vector2(SheetTopLeft.x, -SheetTopLeft.y * yFix), sheetSprite.rect.size, Image.Type.Simple);
            RectTransform sheetRt = sheet.rectTransform;

            // ---- Cartel "NIVELES" pegado con cinta en la esquina superior derecha
            Sprite cartelSprite = Art("Menu_Niveles/Cartel_Niveles.png");
            FindOrCreateImage(sheetRt, "Cartel", cartelSprite, Color.white, topLeft, topLeft,
                CartelOffsetInSheet, cartelSprite.rect.size, Image.Type.Simple);

            // ---- Siluetas del color del papel (tapan el garabato de un nivel desbloqueado)
            var covers = new Image[5];
            CoverResult[] coverArt = CreateRowCovers("Menu_Niveles/Lista_Niveles.png");
            for (int i = 1; i < 5; i++)
            {
                covers[i] = FindOrCreateImage(sheetRt, "Level" + (i + 1) + "Cover", coverArt[i].sprite, Color.white, topLeft, topLeft,
                    new Vector2(coverArt[i].topLeft.x, -coverArt[i].topLeft.y), coverArt[i].size, Image.Type.Simple);
            }
            // ---- Cable jack (entra desde la derecha; se activa por script tras el paneo)
            Sprite cableSprite = Art("Menu_Niveles/Hover_Seleccion.png");
            Image cable = FindOrCreateImage(layer, "LevelCable", cableSprite, Color.white, topLeft, topLeft,
                Vector2.zero, cableSprite.rect.size, Image.Type.Simple);
            var marker = GetOrAdd<SelectionMarker>(cable.gameObject);

            // ---- Zonas de clic de los 5 niveles
            var buttons = new Button[5];
            var labels = new TMP_Text[5];
            var hotspots = new RectTransform[5];
            var feedback = new LockedLevelFeedback[5];
            for (int i = 0; i < 5; i++)
            {
                Rect hs = RowHotspots[i];
                Image hit = FindOrCreateImage(sheetRt, "Level" + (i + 1) + "Button", null, Color.clear, topLeft, topLeft,
                    new Vector2(hs.x, -hs.y), hs.size, Image.Type.Simple);
                hit.raycastTarget = true; // clear: no se ve pero recibe el puntero (igual que PARTIDA NUEVA)

                var button = GetOrAdd<Button>(hit.gameObject);
                button.transition = Selectable.Transition.ColorTint;
                button.targetGraphic = null;
                hotspots[i] = hit.rectTransform;
                buttons[i] = button;
                feedback[i] = GetOrAdd<LockedLevelFeedback>(hit.gameObject);

                if (i > 0)
                {
                    // Texto del título: vértices blancos y color por ColorTint (el tinte multiplica): negro normal, rojo en hover.
                    TMP_Text label = FindOrCreateText(hit.transform, "Label", "", 46f, TextAlignmentOptions.MidlineLeft, topLeft,
                        topLeft, Vector2.zero, Vector2.zero, Color.white);
                    label.rectTransform.anchorMin = Vector2.zero;
                    label.rectTransform.anchorMax = Vector2.one;
                    label.rectTransform.offsetMin = new Vector2(14f, 0f);
                    label.rectTransform.offsetMax = Vector2.zero;
                    label.textWrappingMode = TextWrappingModes.NoWrap;
                    label.overflowMode = TextOverflowModes.Overflow;
                    labels[i] = label;

                    button.targetGraphic = label;
                    ColorBlock c = button.colors;
                    c.normalColor = new Color(0.05f, 0.05f, 0.05f, 1f);
                    c.highlightedColor = new Color(0.88f, 0.08f, 0.08f, 1f);
                    c.selectedColor = new Color(0.88f, 0.08f, 0.08f, 1f);
                    c.pressedColor = new Color(0.6f, 0.04f, 0.04f, 1f);
                    c.disabledColor = c.normalColor;
                    c.colorMultiplier = 1f;
                    c.fadeDuration = 0.08f;
                    button.colors = c;
                }
                else
                {
                    button.transition = Selectable.Transition.None; // el nivel 1 ya está dibujado en rojo
                }
                AddMarkerTarget(button, marker);
            }

            // ---- VOLVER: la marca roja se dibuja sobre el rótulo de la hoja (mismos píxeles) al resaltar
            Sprite volverSprite = Art("Menu_Niveles/Botón_Volver.png");
            Button back = CreateArtButton(sheetRt, "BackButton", volverSprite, topLeft,
                new Vector2(VolverTopLeftInSheet.x, -VolverTopLeftInSheet.y), 1f);
            back.GetComponent<RectTransform>().pivot = topLeft;
            ColorBlock bc = back.colors;
            bc.normalColor = new Color(1f, 1f, 1f, 0f); // en reposo se ve el rótulo negro de la hoja
            bc.highlightedColor = new Color(0.88f, 0.08f, 0.08f, 1f);
            bc.selectedColor = new Color(0.88f, 0.08f, 0.08f, 1f);
            bc.pressedColor = new Color(0.6f, 0.04f, 0.04f, 1f);
            bc.fadeDuration = 0.08f;
            back.colors = bc;
            AddMarkerTarget(back, marker);

            // ---- Cable: apunta al nivel 1 al abrirse; la esquina sup. izq. queda sobre el borde derecho de la zona de clic
            // (medido en el boceto: enchufe 2 px a la derecha del texto y la esquina del sprite 21 px sobre el centro de la fila).
            SetRefs(marker, ("_marker", cable.rectTransform), ("_defaultTarget", hotspots[0]));
            var markerSo = new SerializedObject(marker);
            markerSo.FindProperty("_placement").enumValueIndex = (int)SelectionMarker.Placement.RightOfTarget;
            markerSo.FindProperty("_offset").vector2Value = new Vector2(2f, 21f);
            markerSo.ApplyModifiedPropertiesWithoutUndo();
            cable.gameObject.SetActive(false);

            var screen = GetOrAdd<LevelSelectScreen>(root.gameObject);
            SetRefArray(screen, "_levelButtons", buttons);
            SetRefArray(screen, "_levelLabels", labels);
            SetRefArray(screen, "_hotspots", hotspots);
            SetRefArray(screen, "_covers", covers);
            SetRefArray(screen, "_lockedFeedback", feedback);
            SetRefs(screen, ("_back", back));
            return screen;
        }

        private struct CoverResult
        {
            public Sprite sprite;
            public Vector2 topLeft; // esquina superior izquierda en px de la hoja (y hacia abajo)
            public Vector2 size;
        }

        /// <summary>
        /// Siluetas que tapan el garabato de los niveles 2 a 5 (ADR-053). La máscara sale de la PROPIA HOJA (todo píxel más oscuro
        /// que el papel, que es blanco puro), no del sprite del rótulo: así también se tapan los trazos finos y claros que el sprite
        /// no incluye. La tinta se agrupa en trazos conectados (con una dilatación de 2 px para unir fragmentos) y cada trazo se
        /// asigna a la fila cuyo rótulo más se le superpone; así la silueta de una fila nunca toca la A tachada de la vecina,
        /// aunque sus cajas se solapen unos px. El alfa es esa tinta dilatada 3 px y el RGB, el promedio local (radio 16 px) del
        /// papel sin tinta de la propia hoja (imágenes integrales): acompaña el grano y el degradé y no deja "fantasma".
        /// Se escriben en Art/Placeholders y se reimportan como sprite en cada corrida del generador.
        /// </summary>
        private static CoverResult[] CreateRowCovers(string sheetPath)
        {
            Color32[] sh = ReadPixels(sheetPath, out int sw, out int shh);
            var results = new CoverResult[5];

            // Rótulos (alfa) por fila, para asignar cada trazo a su fila.
            var spriteAlpha = new Color32[5][];
            var spriteW = new int[5];
            var spriteH = new int[5];
            for (int r = 1; r < 5; r++) spriteAlpha[r] = ReadPixels("Menu_Niveles/" + RowSpriteFiles[r], out spriteW[r], out spriteH[r]);

            const int inkBelow = 250;           // el papel es 255: todo lo más oscuro es tinta (incluso los trazos finos y claros)
            const int winX0 = 27, winX1 = 560;  // sin el borde de la hoja ni la sombra del lado derecho
            const int winY0 = 225, winY1 = 632; // desde bajo el nivel 1 hasta sobre VOLVER

            var ink = new bool[sw * shh];
            for (int y = winY0; y < winY1; y++)
            {
                for (int x = winX0; x < winX1; x++)
                {
                    Color32 c = sh[(shh - 1 - y) * sw + x];
                    ink[y * sw + x] = (c.r + c.g + c.b) / 3 < inkBelow;
                }
            }
            bool[] inkNear = Dilate(ink, sw, shh, 2, winX0, winX1, winY0, winY1);

            // Trazos conectados (8 vecinos) sobre la tinta dilatada.
            var label = new int[sw * shh];
            int labels = 0;
            var stack = new System.Collections.Generic.Stack<int>();
            for (int y = winY0; y < winY1; y++)
            {
                for (int x = winX0; x < winX1; x++)
                {
                    int idx = y * sw + x;
                    if (!inkNear[idx] || label[idx] != 0) continue;
                    labels++;
                    label[idx] = labels;
                    stack.Push(idx);
                    while (stack.Count > 0)
                    {
                        int cur = stack.Pop();
                        int cx = cur % sw, cy = cur / sw;
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int nx = cx + dx, ny = cy + dy;
                                if (nx < winX0 || nx >= winX1 || ny < winY0 || ny >= winY1) continue;
                                int ni = ny * sw + nx;
                                if (inkNear[ni] && label[ni] == 0) { label[ni] = labels; stack.Push(ni); }
                            }
                        }
                    }
                }
            }

            // Cada trazo pertenece a la fila con la que más se superpone; sin superposición, a la de centro más cercano.
            var overlap = new int[(labels + 1) * 5];
            var sumY = new double[labels + 1];
            var count = new int[labels + 1];
            for (int y = winY0; y < winY1; y++)
            {
                for (int x = winX0; x < winX1; x++)
                {
                    int l = label[y * sw + x];
                    if (l == 0 || !ink[y * sw + x]) continue;
                    sumY[l] += y; count[l]++;
                    for (int r = 1; r < 5; r++)
                    {
                        int lx = x - (int)RowSpriteTopLeft[r].x, ly = y - (int)RowSpriteTopLeft[r].y;
                        if (lx < 0 || ly < 0 || lx >= spriteW[r] || ly >= spriteH[r]) continue;
                        if (spriteAlpha[r][(spriteH[r] - 1 - ly) * spriteW[r] + lx].a > 40) overlap[l * 5 + r]++;
                    }
                }
            }
            var owner = new int[labels + 1];
            for (int l = 1; l <= labels; l++)
            {
                int best = 0, bestCount = 0;
                for (int r = 1; r < 5; r++)
                {
                    if (overlap[l * 5 + r] > bestCount) { bestCount = overlap[l * 5 + r]; best = r; }
                }
                if (best == 0 && count[l] > 0)
                {
                    double cy = sumY[l] / count[l], bestDist = double.MaxValue;
                    for (int r = 1; r < 5; r++)
                    {
                        double centre = RowSpriteTopLeft[r].y + spriteH[r] * 0.5;
                        if (System.Math.Abs(cy - centre) < bestDist) { bestDist = System.Math.Abs(cy - centre); best = r; }
                    }
                }
                owner[l] = best;
            }

            // Papel sin tinta (de TODA la hoja) para el promedio local: imágenes integrales de R, G, B y cantidad.
            bool[] inkAny = Dilate(ink, sw, shh, 3, winX0, winX1, winY0, winY1);
            int iw = sw + 1;
            var iR = new double[iw * (shh + 1)];
            var iG = new double[iw * (shh + 1)];
            var iB = new double[iw * (shh + 1)];
            var iN = new double[iw * (shh + 1)];
            for (int y = 0; y < shh; y++)
            {
                double rowR = 0, rowG = 0, rowB = 0, rowN = 0;
                for (int x = 0; x < sw; x++)
                {
                    Color32 c = sh[(shh - 1 - y) * sw + x]; // las filas de GetPixels32 van de abajo hacia arriba
                    if (c.a == 255 && (c.r + c.g + c.b) / 3 >= inkBelow && !inkAny[y * sw + x]) { rowR += c.r; rowG += c.g; rowB += c.b; rowN += 1; }
                    int i = (y + 1) * iw + (x + 1);
                    iR[i] = iR[i - iw] + rowR; iG[i] = iG[i - iw] + rowG; iB[i] = iB[i - iw] + rowB; iN[i] = iN[i - iw] + rowN;
                }
            }

            const int blur = 16;
            for (int r = 1; r < 5; r++)
            {
                // Tinta de esta fila + su dilatación 3 px.
                var mine = new bool[sw * shh];
                int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
                for (int y = winY0; y < winY1; y++)
                {
                    for (int x = winX0; x < winX1; x++)
                    {
                        int idx = y * sw + x;
                        if (!ink[idx] || owner[label[idx]] != r) continue;
                        mine[idx] = true;
                        if (x < minX) minX = x; if (x > maxX) maxX = x;
                        if (y < minY) minY = y; if (y > maxY) maxY = y;
                    }
                }
                bool[] cover = Dilate(mine, sw, shh, 3, 0, sw, 0, shh);

                // Caja de la silueta: la tinta de la fila (más margen), siempre dentro de la hoja.
                int bx0 = Mathf.Max(0, minX - 4), bx1 = Mathf.Min(sw, maxX + 5);
                int by0 = Mathf.Max(0, minY - 4), by1 = Mathf.Min(shh, maxY + 5);
                int w = bx1 - bx0, h = by1 - by0;
                var outPx = new Color32[w * h];
                for (int y = 0; y < h; y++)
                {
                    for (int x = 0; x < w; x++)
                    {
                        int gx = bx0 + x, gy = by0 + y;
                        byte a = cover[gy * sw + gx] ? (byte)255 : (byte)0;
                        int x0 = Mathf.Max(0, gx - blur), x1 = Mathf.Min(sw, gx + blur + 1);
                        int y0 = Mathf.Max(0, gy - blur), y1 = Mathf.Min(shh, gy + blur + 1);
                        double n = IntegralSum(iN, iw, x0, y0, x1, y1);
                        byte rr = 255, gg = 255, bb = 255;
                        if (n > 0)
                        {
                            rr = (byte)(IntegralSum(iR, iw, x0, y0, x1, y1) / n);
                            gg = (byte)(IntegralSum(iG, iw, x0, y0, x1, y1) / n);
                            bb = (byte)(IntegralSum(iB, iw, x0, y0, x1, y1) / n);
                        }
                        outPx[(h - 1 - y) * w + x] = new Color32(rr, gg, bb, a);
                    }
                }

                Directory.CreateDirectory(ArtDir);
                string path = ArtDir + "/RowCover_" + (r + 1) + "_Placeholder.png";
                var outTex = new Texture2D(w, h, TextureFormat.RGBA32, false);
                outTex.SetPixels32(outPx);
                outTex.Apply();
                File.WriteAllBytes(path, outTex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(outTex);

                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.spritePixelsPerUnit = 100f;
                importer.mipmapEnabled = false;
                importer.filterMode = FilterMode.Bilinear;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.alphaIsTransparency = true;
                importer.SaveAndReimport();

                results[r] = new CoverResult
                {
                    sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path),
                    topLeft = new Vector2(bx0, by0),
                    size = new Vector2(w, h)
                };
            }
            return results;
        }

        /// <summary>Dilatación circular de una máscara dentro de una ventana (los píxeles de fuera de la ventana no se tocan).</summary>
        private static bool[] Dilate(bool[] src, int w, int h, int radius, int x0, int x1, int y0, int y1)
        {
            var dst = new bool[src.Length];
            int r2 = radius * radius + 1;
            for (int y = y0; y < y1; y++)
            {
                for (int x = x0; x < x1; x++)
                {
                    if (!src[y * w + x]) continue;
                    for (int dy = -radius; dy <= radius; dy++)
                    {
                        int yy = y + dy;
                        if (yy < 0 || yy >= h) continue;
                        for (int dx = -radius; dx <= radius; dx++)
                        {
                            int xx = x + dx;
                            if (xx < 0 || xx >= w || dx * dx + dy * dy > r2) continue;
                            dst[yy * w + xx] = true;
                        }
                    }
                }
            }
            return dst;
        }

        // Suma de una imagen integral en [x0,x1) × [y0,y1).
        private static double IntegralSum(double[] integral, int stride, int x0, int y0, int x1, int y1)
        {
            return integral[y1 * stride + x1] - integral[y0 * stride + x1] - integral[y1 * stride + x0] + integral[y0 * stride + x0];
        }
        /// <summary>Lee un PNG de Imports/Art directo del disco (sin depender de que la textura importada sea legible).</summary>
        private static Color32[] ReadPixels(string relativePath, out int width, out int height)
        {
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            try
            {
                tex.LoadImage(File.ReadAllBytes(Path.GetFullPath(ArtImportDir + "/" + relativePath)));
                width = tex.width;
                height = tex.height;
                return tex.GetPixels32();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tex);
            }
        }
        // ---------------- Pausa con arte ----------------

        private static bool PauseArtAvailable()
        {
            return Art("Pantalla_Pausa/Pausa_Papel.png") != null && Art("Pantalla_Pausa/Boton_Reanudar.png") != null
                   && Art("Pantalla_Pausa/Boton_Reiniciar.png") != null && Art("Pantalla_Pausa/Boton_Opciones.png") != null
                   && Art("Pantalla_Pausa/Boton_Salir.png") != null && Art("Pantalla_Pausa/Selección_Marca+Flecha.png") != null;
        }

        /// <summary>
        /// Hoja de libreta rasgada con "PAUSA" y la calavera dibujados; los 4 botones (versiones rotadas, como el boceto) van
        /// debajo y la marca "Selección_Marca+Flecha" subraya el botón enfocado. Los botones se agrandan ×1,6 para que el
        /// texto escrito a máquina se lea.
        /// </summary>
        // Hoja de la pausa un 17 % más chica (ADR-052): antes ×1,2 (924 de 1080 px de alto, pisaba el HUD superior y los
        // receptáculos), ahora ×1,2 × 0,83 ≈ ×1,0. Los botones y sus posiciones son hijos de la hoja con tamaños absolutos:
        // se escalan con el mismo factor para conservar la composición.
        // 0,83 (−17 %) dejaba la hoja rozando el HUD; 0,72 la deja en ≈ 665 px de alto con aire arriba y abajo.
        private const float PauseSheetScale = 0.72f;

        // Marcador de selección de la pausa (BelowTargetRight). Los botones son sprites con el texto dibujado y recortados al
        // ras, así que su rectángulo YA es la caja de la palabra; lo que lo alejaba era anclar el borde superior del sprite del
        // marcador, que lleva la línea en su parte baja. Offset Y = px entre la palabra y el borde superior de la línea
        // (negativo = debajo). Ancho = 1,05 × la palabra; el 40 % de la marca sobresale a la derecha (gancho y flecha al costado).
        private const float PauseMarkerOffsetX = 0f;
        private const float PauseMarkerOffsetY = -3f;
        private const float PauseMarkerWidthFactor = 1.05f;
        private const float PauseMarkerUnderlineTop = 41f / 64f; // fila donde empieza la línea en Selección_Marca+Flecha.png
        private const float PauseMarkerRightOverhang = 0.4f;

        private static PauseMenuScreen BuildPauseWithArt(RectTransform root)
        {
            float k = PauseSheetScale;
            Sprite paperSprite = Art("Pantalla_Pausa/Pausa_Papel.png");
            Image paper = FindOrCreateImage(root, "Paper", paperSprite, Color.white, Center, Center, Vector2.zero,
                paperSprite.rect.size * (1.2f * k), Image.Type.Simple); // centrada en pantalla (anclaje y posición 0,0)
            RectTransform p = paper.rectTransform;

            Sprite markSprite = Art("Pantalla_Pausa/Selección_Marca+Flecha.png");
            Image mark = FindOrCreateImage(p, "SelectionMark", markSprite, Color.white, Center, new Vector2(0.5f, 1f), Vector2.zero,
                markSprite.rect.size, Image.Type.Simple);
            var marker = GetOrAdd<SelectionMarker>(mark.gameObject);

            float s = 1.6f * k;
            Button resume = CreateArtButton(p, "ResumeButton", Art("Pantalla_Pausa/Boton_Reanudar.png"), Center, new Vector2(0f, 30f * k), s);
            Button restart = CreateArtButton(p, "RestartButton", Art("Pantalla_Pausa/Boton_Reiniciar.png"), Center, new Vector2(0f, -100f * k), s);
            Button options = CreateArtButton(p, "OptionsButton", Art("Pantalla_Pausa/Boton_Opciones.png"), Center, new Vector2(0f, -230f * k), s);
            Button exit = CreateArtButton(p, "ExitButton", Art("Pantalla_Pausa/Boton_Salir.png"), Center, new Vector2(0f, -360f * k), s);

            SetRefs(marker, ("_marker", mark.rectTransform), ("_defaultTarget", (RectTransform)resume.transform));
            var markerSo = new SerializedObject(marker);
            markerSo.FindProperty("_placement").enumValueIndex = (int)SelectionMarker.Placement.BelowTargetRight; // flecha al final de la palabra
            // Subrayado limpio bajo la palabra (ADR-052): el offset vertical era +6 (hacia ARRIBA, sobre las letras); ahora
            // baja unos px para que el borde superior de la marca quede debajo del texto. La marca se ancla al borde derecho de
            // la palabra (BelowTargetRight) y mide el 80 % de su ancho (antes 125 %, centrada): la flecha queda alineada con
            // el final de la palabra y el subrayado no se acerca a la opción de abajo aunque la palabra sea ancha.
            markerSo.FindProperty("_offset").vector2Value = new Vector2(PauseMarkerOffsetX, PauseMarkerOffsetY);
            markerSo.FindProperty("_widthFactor").floatValue = PauseMarkerWidthFactor;
            markerSo.FindProperty("_underlineTopFraction").floatValue = PauseMarkerUnderlineTop;
            markerSo.FindProperty("_rightOverhang").floatValue = PauseMarkerRightOverhang;
            markerSo.ApplyModifiedPropertiesWithoutUndo();
            AddMarkerTarget(resume, marker);
            AddMarkerTarget(restart, marker);
            AddMarkerTarget(options, marker);
            AddMarkerTarget(exit, marker);

            var screen = GetOrAdd<PauseMenuScreen>(root.gameObject);
            SetRefs(screen, ("_resume", resume), ("_restart", restart), ("_options", options), ("_exit", exit));
            return screen;
        }
    }
}
