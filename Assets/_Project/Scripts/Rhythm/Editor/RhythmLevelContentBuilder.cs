using System.IO;
using DiosPunk.Flow;
using UnityEditor;
using UnityEngine;

namespace DiosPunk.Rhythm.Editor
{
    /// <summary>
    /// Contenido de los 5 niveles: LevelData, DialogueData pre y pos-nivel (guion definitivo de los niveles 1 a 3; 4 y 5
    /// provisionales, ADR-051), SongData con su chart y su audio placeholder (metrónomo a distinto BPM), y el epílogo
    /// (texto aún de borrador).
    /// </summary>
    public static partial class RhythmTestSetupBuilder
    {
        private const string EpiloguePath = DialogueDir + "/Dialogue_Epilogue.asset";

        private struct LevelSpec
        {
            public string title, stage, difficulty, songName;
            public float bpm;
            public int beats;
            public int offbeatEvery;
            public int warmupBeats;       // beats iniciales a media densidad
            public float speed;           // multiplicador de velocidad de caída del nivel
            public bool debuffs, punk;    // mecánicas activas (revelación progresiva)
            public float firstDebuff;     // segundo del primer debuff (0 = igual al intervalo)
            public float debuffInterval;  // segundos entre debuffs
            public string stageTheme;     // StageTheme (Resources/Stages) con el arte definitivo; null = placeholders
        }

        // Dificultad creciente y orgánica: BPM, duración y contratiempos suben de a poco; el nivel 2 entra con
        // media densidad y cae más lento para que el paso desde el nivel 1 no sea un salto brusco.
        private static readonly LevelSpec[] Specs =
        {
            // Nivel 1: ritmo puro (sin debuffs ni Modo Punk), lento y con la primera mitad a media densidad.
            new LevelSpec { title = "Nivel 1 - Nace el Dios Punk", stage = "El cuarto", difficulty = "Facil", songName = "Song_01_Comienzos", bpm = 100f, beats = 56, offbeatEvery = 0, warmupBeats = 28, speed = 0.78f,
                debuffs = false, punk = false, firstDebuff = 0f, debuffInterval = 25f, stageTheme = Stage01Name },
            // Nivel 2: primer debuff a los 30 s, Modo Punk como salvavidas, notas más espaciadas (sin contratiempos).
            new LevelSpec { title = "Nivel 2 - El ensayo", stage = "El garaje", difficulty = "Facil", songName = "Song_02_SuenosPunkRock", bpm = 110f, beats = 64, offbeatEvery = 0, warmupBeats = 32, speed = 0.82f,
                debuffs = true, punk = true, firstDebuff = 30f, debuffInterval = 30f },
            // Niveles 3 a 5: escalada gradual de velocidad, contratiempos y frecuencia de debuffs (28 s, 25 s y 22 s).
            // Nivel 3: pulso principal; los primeros 12 beats a media densidad y un contratiempo aislado cada 8 beats.
            new LevelSpec { title = "Nivel 3 - Sueños Punk Rock", stage = "La peatonal", difficulty = "Media", songName = "Song_03_PeatonalCordoba", bpm = 120f, beats = 72, offbeatEvery = 8, warmupBeats = 12, speed = 0.86f,
                debuffs = true, punk = true, firstDebuff = 0f, debuffInterval = 28f },
            new LevelSpec { title = "Nivel 4 - Solo", stage = "Las escalinatas", difficulty = "Media", songName = "Song_04_FacultadDeMedicina", bpm = 130f, beats = 80, offbeatEvery = 4, warmupBeats = 0, speed = 0.92f,
                debuffs = true, punk = true, firstDebuff = 0f, debuffInterval = 25f },
            new LevelSpec { title = "Nivel 5 - Escapar", stage = "El escenario final", difficulty = "Dificil", songName = "Song_05_LuchaInterior", bpm = 140f, beats = 96, offbeatEvery = 3, warmupBeats = 0, speed = 0.98f,
                debuffs = true, punk = true, firstDebuff = 0f, debuffInterval = 22f }
        };

        // Nota raíz (Hz) del acorde de potencia del stem punk de cada nivel: E2, G2, A2, D2, F2.
        private static readonly float[] StemRoots = { 82.41f, 98f, 110f, 73.42f, 87.31f };

        // ---------------- Canciones (audio + chart) ----------------

        private static SongData[] CreateLevelSongs()
        {
            Directory.CreateDirectory(SongDir);
            var songs = new SongData[Specs.Length];

            for (int i = 0; i < Specs.Length; i++)
            {
                LevelSpec spec = Specs[i];

                // Nivel 1: canción y chart definitivos del equipo (si están en Imports); no se generan placeholders.
                if (i == 0)
                {
                    SongData real = ConfigureRealLevel1($"{SongDir}/{spec.songName}.asset");
                    if (real != null)
                    {
                        songs[0] = real;
                        continue;
                    }
                    Debug.LogWarning("[Levels] Faltan el audio o el chart real del nivel 1 en Imports: se usa el placeholder.");
                }

                string wavPath = $"{AudioDir}/Level{i + 1}_{spec.bpm:0}BPM.wav";
                WriteClickTrackWav(wavPath, spec.bpm, FirstBeatSeconds, spec.beats, 1.5f);
                AssetDatabase.ImportAsset(wavPath, ImportAssetOptions.ForceUpdate);

                var importer = (AudioImporter)AssetImporter.GetAtPath(wavPath);
                importer.forceToMono = true;
                AudioImporterSampleSettings settings = importer.defaultSampleSettings;
                settings.loadType = AudioClipLoadType.DecompressOnLoad;
                settings.compressionFormat = AudioCompressionFormat.PCM;
                importer.defaultSampleSettings = settings;
                importer.SaveAndReimport();
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(wavPath);

                // Segunda mezcla (guitarra distorsionada) para el Modo Punk, alineada con la base.
                AudioClip punkStem = CreatePunkStemClip($"{AudioDir}/Level{i + 1}_{spec.bpm:0}BPM_PunkStem.wav",
                    spec.bpm, FirstBeatSeconds, spec.beats, StemRoots[i % StemRoots.Length]);

                string songPath = $"{SongDir}/{spec.songName}.asset";
                var song = AssetDatabase.LoadAssetAtPath<SongData>(songPath);
                if (song == null)
                {
                    song = ScriptableObject.CreateInstance<SongData>();
                    AssetDatabase.CreateAsset(song, songPath);
                }

                var so = new SerializedObject(song);
                // El título del nivel ya trae el número ("Nivel 2 - El ensayo"): el de la canción usa solo el nombre del acto.
                int dash = spec.title.IndexOf(" - ", System.StringComparison.Ordinal);
                string actName = dash >= 0 ? spec.title.Substring(dash + 3) : spec.title;
                so.FindProperty("_title").stringValue = actName + " (placeholder " + spec.bpm.ToString("0") + " BPM)";
                so.FindProperty("_audioClip").objectReferenceValue = clip;
                so.FindProperty("_punkStemClip").objectReferenceValue = punkStem;
                so.FindProperty("_leadInSeconds").floatValue = 2f;
                so.FindProperty("_useHitPlaceholderSfx").boolValue = true; // audio de metrónomo: los aciertos suenan con los SFX placeholder
                so.FindProperty("_bpm").floatValue = spec.bpm;
                so.FindProperty("_testFirstBeatSeconds").floatValue = FirstBeatSeconds;
                so.FindProperty("_testBeatCount").intValue = spec.beats;
                so.FindProperty("_testOffbeatEvery").intValue = spec.offbeatEvery;
                so.FindProperty("_testWarmupBeats").intValue = spec.warmupBeats;
                so.ApplyModifiedPropertiesWithoutUndo();

                var method = typeof(SongData).GetMethod("GenerateTestChart",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                method.Invoke(song, null);

                // Nivel 2: notas alargadas de prueba al inicio (el chart del Nivel 1 definitivo no se toca).
                if (i == 1) AddTestHolds(song, spec.bpm);

                EditorUtility.SetDirty(song);
                AssetDatabase.SaveAssetIfDirty(song);
                songs[i] = song;
            }
            return songs;
        }

        // Notas alargadas de prueba (ADR-050) en la zona de media densidad del Nivel 2: beats 4, 8 y 12 con 2, 1,5 y 3 beats
        // de duración. Cada una termina antes de la siguiente nota de su mismo carril.
        private static readonly (int beat, float beats)[] TestHolds = { (4, 2f), (8, 1.5f), (12, 3f) };

        private static void AddTestHolds(SongData song, float bpm)
        {
            var so = new SerializedObject(song);
            SerializedProperty notes = so.FindProperty("_notes");
            double beatSeconds = 60.0 / bpm;
            int applied = 0;

            for (int h = 0; h < TestHolds.Length; h++)
            {
                double t = FirstBeatSeconds + TestHolds[h].beat * beatSeconds;
                for (int n = 0; n < notes.arraySize; n++)
                {
                    SerializedProperty el = notes.GetArrayElementAtIndex(n);
                    if (System.Math.Abs(el.FindPropertyRelative("targetTimeDSP").doubleValue - t) > 0.001) continue;
                    el.FindPropertyRelative("durationSeconds").floatValue = (float)(TestHolds[h].beats * beatSeconds);
                    applied++;
                    break;
                }
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            Debug.Log("[Levels] Nivel 2: " + applied + " notas alargadas de prueba (beats 4, 8 y 12).");
        }

        // ---------------- Niveles ----------------

        private static LevelData[] CreateLevels(DialogueData[] dialogues, DialogueData[] postDialogues)
        {
            var levels = new LevelData[Specs.Length];
            for (int i = 0; i < levels.Length; i++)
            {
                string path = $"{LevelDir}/Level_{i + 1:00}.asset";
                var level = AssetDatabase.LoadAssetAtPath<LevelData>(path);
                if (level == null)
                {
                    level = ScriptableObject.CreateInstance<LevelData>();
                    AssetDatabase.CreateAsset(level, path);
                }

                var so = new SerializedObject(level);
                so.FindProperty("_title").stringValue = Specs[i].title;
                so.FindProperty("_stage").stringValue = Specs[i].stage;
                so.FindProperty("_difficulty").stringValue = Specs[i].difficulty;
                so.FindProperty("_songResource").stringValue = Specs[i].songName;
                so.FindProperty("_dialogue").objectReferenceValue = dialogues[i];
                so.FindProperty("_postLevelDialogue").objectReferenceValue = postDialogues[i];
                so.FindProperty("_noteSpeedMultiplier").floatValue = Specs[i].speed;
                so.FindProperty("_enableDebuffs").boolValue = Specs[i].debuffs;
                so.FindProperty("_enablePunkMode").boolValue = Specs[i].punk;
                // Arte definitivo solo si el StageTheme existe (si falta el arte importado, el nivel queda con placeholders).
                bool hasTheme = !string.IsNullOrEmpty(Specs[i].stageTheme) &&
                                AssetDatabase.LoadAssetAtPath<StageTheme>($"{StageDir}/{Specs[i].stageTheme}.asset") != null;
                so.FindProperty("_stageThemeResource").stringValue = hasTheme ? Specs[i].stageTheme : string.Empty;
                so.FindProperty("_firstDebuffSeconds").floatValue = Specs[i].firstDebuff;
                so.FindProperty("_debuffIntervalSeconds").floatValue = Specs[i].debuffInterval;
                so.ApplyModifiedPropertiesWithoutUndo();

                EditorUtility.SetDirty(level);
                levels[i] = level;
            }
            return levels;
        }

        /// <summary>Comprueba que cada nivel enlaza narrativa, preparación (datos) y chart.</summary>
        private static void ValidateLevels(LevelCatalog catalog)
        {
            bool ok = true;
            for (int i = 0; i < catalog.Count; i++)
            {
                LevelData level = catalog.Levels[i];
                SongData song = level != null ? level.LoadSong() : null;
                string problem = level == null ? "LevelData vacio"
                    : level.Dialogue == null || level.Dialogue.Lines.Length == 0 ? "sin dialogo"
                    : song == null ? "no se encuentra la cancion '" + level.SongResource + "' en Resources/Songs"
                    : song.Notes.Length == 0 ? "chart vacio"
                    : song.AudioClip == null ? "cancion sin audio"
                    : level.EnablePunkMode && song.PunkStemClip == null ? "sin stem punk (segunda mezcla)"
                    : song.PunkStemClip != null && (song.PunkStemClip.samples != song.AudioClip.samples || song.PunkStemClip.frequency != song.AudioClip.frequency)
                        ? "el stem punk no coincide en muestras/frecuencia con la pista base"
                    : song.Notes[song.Notes.Length - 1].targetTimeDSP > song.AudioClip.length
                        ? "el chart tiene notas despues del final del audio"
                    : null;

                if (problem != null)
                {
                    ok = false;
                    Debug.LogError($"[Levels] Nivel {i + 1}: {problem}");
                }
            }
            if (ok) Debug.Log("[Levels] Los " + catalog.Count + " niveles enlazan narrativa, cancion, audio y chart.");
        }

        // ---------------- Diálogos ----------------

        private struct Line
        {
            public string speaker, text;
            public bool portrait;
            public Line(string speaker, string text, bool portrait = false) { this.speaker = speaker; this.text = text; this.portrait = portrait; }
        }

        // ---------------- Guion definitivo (ADR-051) ----------------
        // Textos del guion final, uno por línea de diálogo, SIN hablante, SIN retrato y SIN respuestas: son párrafos de
        // narración tal como llegaron. Los niveles 4 y 5 llevan texto provisional hasta recibir los diálogos finales.
        // Importante: estos assets se regeneran con el menú de escenas; el contenido vive en este archivo.

        private static Line[] Narr(params string[] paragraphs)
        {
            var lines = new Line[paragraphs.Length];
            for (int i = 0; i < paragraphs.Length; i++) lines[i] = new Line(string.Empty, paragraphs[i]);
            return lines;
        }

        private static DialogueData[] CreateStoryDialogues(Sprite portrait)
        {
            Directory.CreateDirectory(DialogueDir);
            var dialogues = new DialogueData[5];

            // NIVEL 1 — NACE EL DIOS PUNK
            dialogues[0] = WriteDialogue("Dialogue_01", portrait, null, null, Narr(
                "Javier camina por la peatonal rosarina con la guitarra en la mano y el corazón roto. ¿Cómo podía ser que ella ya no quisiera saber nada, después de todo lo que habían vivido?",
                "La ruptura lo había empujado a canalizar su dolor a través de la música, y él no era de los que aceptan la tragedia sin más. ¿Y si las canciones que le había escrito podían llamar su atención?",
                "Quería que ella escuchara cuánto la amaba. Plata para aparecer en la radio no había, por lo que la calle iba a ser el escenario. Ataviado con un disfraz para ocultar su identidad, Javier inicia su romántica cruzada y el aire se carga de divinidad punk…"));

            // NIVEL 2 — EL ENSAYO
            dialogues[1] = WriteDialogue("Dialogue_02", portrait, null, null, Narr(
                "El Dios Punk profesaba un amor profundo por la música, y necesitaba ser escuchado. No faltaban los amigos que compartían el sentimiento, y pronto se armó una banda que bautizó como Sueños Punk Rock.",
                "La formación está acuartelada en su pieza. Las paredes, todas escritas y cubiertas de pósters de bandas. Los muebles, agujereados por estrellitas ninja. Intentan ensayar mientras la mamá de Javier los asedia para que paren de hacer ruido.",
                "Lo que ella no entiende es que el punk es así…"));

            // NIVEL 3 — SUEÑOS PUNK ROCK
            dialogues[2] = WriteDialogue("Dialogue_03", portrait, null, null, Narr(
                "La banda estaba en la cresta de la ola. Sueños Punk Rock sonaba seguido en el under, y el Dios Punk y su disfraz ya eran ampliamente reconocidos. Tenía tanto miedo de que alguien le robase el nombre del grupo que había viajado a Buenos Aires para patentarlo.",
                "Aunque no todo era color de rosa. Para los más puristas del ambiente, llamarse a sí mismo “Dios Punk” era una ofensa al género. Le arrojaban latas y botellas al escenario.",
                "Pero esa noche era distinta. Mientras el Dios Punk estaba ocupado preparando su disfraz, el resto de la banda se percató de un hombre trajeado que había ido específicamente a ver a Sueños Punk Rock. Los compañeros de Javier se frotaron las manos: “¡un productor!”. Tenían que darlo todo esa noche, aunque fuera bajo una tempestad de latitas…"));

            // NIVEL 4 — SOLO (texto provisional hasta recibir los diálogos finales)
            dialogues[3] = WriteDialogue("Dialogue_04", portrait, null, null, Narr(
                "Ya sin la banda, el Dios Punk vuelve a la peatonal rosarina, donde los comerciantes intentan que deje de tocar."));

            // NIVEL 5 — ESCAPAR (texto provisional hasta recibir los diálogos finales)
            dialogues[4] = WriteDialogue("Dialogue_05", portrait, null, null, Narr(
                "Un mundo psicodélico dentro de sus propios fanzines. La mamá, los puristas del punk y los comerciantes convergen en el desenlace final."));

            return dialogues;
        }

        /// <summary>
        /// Narrativa pos-nivel (se muestra al completar la canción, antes de los resultados). Los niveles 4 y 5 quedan con el
        /// asset creado pero SIN líneas: el flujo los salta y pasa directo a resultados hasta que lleguen los textos finales.
        /// </summary>
        private static DialogueData[] CreatePostLevelDialogues(Sprite portrait)
        {
            var dialogues = new DialogueData[5];

            dialogues[0] = WriteDialogue("Dialogue_01_Post", portrait, null, null, Narr(
                "Y fue así como, protegido por la capucha de su disfraz, se dedicó a cantar sobre su profundo amor con más emoción que acordes aprendidos.",
                "Finalmente, llegó a sus oídos que su exnovia se había enterado, y dijo que le había dado asco. Javier no podía estar más contento, ¡se había enterado!",
                "La calle presenciaba el nacimiento del Dios Punk."));

            dialogues[1] = WriteDialogue("Dialogue_02_Post", portrait, null, null, Narr(
                "Los instrumentos se sincronizan triunfalmente en una melodía con más ruido que armonía. Sueños Punk Rock no comienza con un cover como muchas otras bandas, sino con las canciones escritas por su Dios.",
                "La mamá de dicho Dios irrumpe en la habitación aprovechando la pausa que trajo el final de la canción. Los había llamado hace rato para tomar la merienda.",
                "Uno de los integrantes de la banda sonríe para sus adentros al ver la sombría figura encapuchada de su compañero mojando vainillas en chocolatada."));

            dialogues[2] = WriteDialogue("Dialogue_03_Post", portrait, null, null, Narr(
                "La banda tocó con la misma energía de siempre. El Dios Punk gritó y bailó triunfante al ritmo de guitarras estruendosas. ¿Pero qué había sido del hombre trajeado?",
                "Un par de chicos lo siguió tras finalizar el recital. El hombre caminó y caminó por cuadras y cuadras en la noche rosarina. Cuando estaba claro que no iban a conseguir respuestas, se cansaron y decidieron abandonar la investigación. Al día siguiente, le preguntaron a Dios Punk si conocía al misterioso individuo.",
                "“¡Ah sí! Ese es un croto que vive cerca de mi casa y lo invité.”"));

            // Niveles 4 y 5: sin líneas todavía.
            dialogues[3] = WriteDialogue("Dialogue_04_Post", portrait, null, null, new Line[0]);
            dialogues[4] = WriteDialogue("Dialogue_05_Post", portrait, null, null, new Line[0]);

            return dialogues;
        }

        private static DialogueData CreateEpilogue(Sprite portrait)
        {
            return WriteDialogue("Dialogue_Epilogue", portrait, null, null, new[]
            {
                new Line("Narrador", "El Dios Punk tocó en cuartos, garajes, bares, escalinatas y calles. En todos lados con la misma convicción."),
                new Line("Narrador", "Este juego no cuenta cómo terminó la historia. Cuenta cómo sonaba."),
                new Line("Narrador", "Sonaba a fotocopia, a pegamento, a amplificador prendido y a ganas de ser escuchado."),
                new Line("Narrador", "Gracias por tocar con él. Que el ruido siga."),
                new Line("Dios Punk", "¡Uno, dos, tres, cuatro!", true)
            });
        }

        private static DialogueData WriteDialogue(string name, Sprite portrait, string choicePrompt, Line[] lines)
        {
            return WriteDialogue(name, portrait, choicePrompt, null, lines);
        }

        private static DialogueData WriteDialogue(string name, Sprite portrait, string choicePrompt, DialogueChoice[] choices, Line[] lines)
        {
            string path = $"{DialogueDir}/{name}.asset";
            var data = AssetDatabase.LoadAssetAtPath<DialogueData>(path);
            if (data == null)
            {
                data = ScriptableObject.CreateInstance<DialogueData>();
                AssetDatabase.CreateAsset(data, path);
            }

            var so = new SerializedObject(data);
            SerializedProperty linesProp = so.FindProperty("_lines");
            linesProp.arraySize = lines.Length;
            for (int i = 0; i < lines.Length; i++)
                SetDialogueLine(linesProp, i, lines[i].speaker, lines[i].text, lines[i].portrait ? portrait : null);

            so.FindProperty("_choicePrompt").stringValue = choicePrompt ?? string.Empty;
            SerializedProperty choicesProp = so.FindProperty("_choices");
            int count = choices != null ? choices.Length : 0;
            choicesProp.arraySize = count;
            for (int i = 0; i < count; i++) SetChoice(choicesProp, i, choices[i].label, choices[i].variable, choices[i].value);

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(data);
            return data;
        }
    }
}
