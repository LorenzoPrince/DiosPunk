using System.IO;
using DiosPunk.Flow;
using UnityEditor;
using UnityEngine;

namespace DiosPunk.Rhythm.Editor
{
    /// <summary>
    /// Contenido de los 5 niveles: LevelData, DialogueData (arco del GDD), SongData con su chart y su audio
    /// placeholder (metrónomo a distinto BPM), y el epílogo. Los textos son un BORRADOR escrito solo a partir del
    /// GDD (lugares, personajes y tono); el equipo debe revisarlos contra la historia real antes de publicar.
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
            new LevelSpec { title = "Comienzos", stage = "El cuarto", difficulty = "Facil", songName = "Song_01_Comienzos", bpm = 100f, beats = 56, offbeatEvery = 0, warmupBeats = 28, speed = 0.78f,
                debuffs = false, punk = false, firstDebuff = 0f, debuffInterval = 25f, stageTheme = Stage01Name },
            // Nivel 2: primer debuff a los 30 s, Modo Punk como salvavidas, notas más espaciadas (sin contratiempos).
            new LevelSpec { title = "Sueños Punk Rock", stage = "El garaje", difficulty = "Facil", songName = "Song_02_SuenosPunkRock", bpm = 110f, beats = 64, offbeatEvery = 0, warmupBeats = 32, speed = 0.82f,
                debuffs = true, punk = true, firstDebuff = 30f, debuffInterval = 30f },
            // Niveles 3 a 5: escalada gradual de velocidad, contratiempos y frecuencia de debuffs (28 s, 25 s y 22 s).
            // Nivel 3: pulso principal; los primeros 12 beats a media densidad y un contratiempo aislado cada 8 beats.
            new LevelSpec { title = "Peatonal Córdoba", stage = "La peatonal", difficulty = "Media", songName = "Song_03_PeatonalCordoba", bpm = 120f, beats = 72, offbeatEvery = 8, warmupBeats = 12, speed = 0.86f,
                debuffs = true, punk = true, firstDebuff = 0f, debuffInterval = 28f },
            new LevelSpec { title = "Facultad de Medicina", stage = "Las escalinatas", difficulty = "Media", songName = "Song_04_FacultadDeMedicina", bpm = 130f, beats = 80, offbeatEvery = 4, warmupBeats = 0, speed = 0.92f,
                debuffs = true, punk = true, firstDebuff = 0f, debuffInterval = 25f },
            new LevelSpec { title = "Lucha Interior", stage = "El escenario final", difficulty = "Dificil", songName = "Song_05_LuchaInterior", bpm = 140f, beats = 96, offbeatEvery = 3, warmupBeats = 0, speed = 0.98f,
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
                so.FindProperty("_title").stringValue = spec.title + " (placeholder " + spec.bpm.ToString("0") + " BPM)";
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

        private static LevelData[] CreateLevels(DialogueData[] dialogues)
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

        private static DialogueData[] CreateStoryDialogues(Sprite portrait)
        {
            Directory.CreateDirectory(DialogueDir);
            var dialogues = new DialogueData[5];

            dialogues[0] = WriteDialogue("Dialogue_01", portrait, null, null, new[]
            {
                new Line("Narrador", "Rosario. Un cuarto chico, una guitarra con las cuerdas justas y muchas ganas de que alguien escuche."),
                new Line("Dios Punk", "Tres acordes alcanzan. Este cuarto suena más fuerte que cualquier estadio.", true),
                new Line("Mamá", "¿Otra vez ensayando? Bajá un poquito el volumen, que los vecinos también tienen oídos."),
                new Line("Dios Punk", "Mamá, los vecinos son mi primer público.", true),
                new Line("Narrador", "Así empezó todo: con ruido, con humor y sin pedir permiso.")
            });

            dialogues[1] = WriteDialogue("Dialogue_02", portrait, "¿Cómo encarás el primer recital?", new[]
            {
                new DialogueChoice { label = "Con calma", variable = ChoiceVariable.Difficulty, value = -1 },
                new DialogueChoice { label = "Como siempre", variable = ChoiceVariable.Difficulty, value = 0 },
                new DialogueChoice { label = "A todo volumen", variable = ChoiceVariable.Difficulty, value = 1 }
            }, new[]
            {
                new Line("Narrador", "Un garaje, amplificadores prestados y una banda con nombre de sueño: Sueños Punk Rock."),
                new Line("Compañero de banda", "Si no sale prolijo, que salga fuerte."),
                new Line("Dios Punk", "Prolijo es para los discos. Nosotros somos de vivo.", true),
                new Line("Amigo", "Hay un bar que nos da la fecha del sábado. ¿Nos animamos?"),
                new Line("Dios Punk", "Claro. Total, lo peor que puede pasar es que suene a punk.", true)
            });

            dialogues[2] = WriteDialogue("Dialogue_03", portrait, "¿Dónde te parás hoy?", new[]
            {
                new DialogueChoice { label = "En la esquina de siempre", variable = ChoiceVariable.ScenarioVariant, value = 0 },
                new DialogueChoice { label = "Frente a la vidriera", variable = ChoiceVariable.ScenarioVariant, value = 1 }
            }, new[]
            {
                new Line("Narrador", "La peatonal Córdoba al mediodía: pasos apurados, vidrieras y un tipo con una guitarra."),
                new Line("Transeúnte", "¿Eso es música o se te cayó la púa al piso?"),
                new Line("Dios Punk", "Es lo que tengo y lo toco igual.", true),
                new Line("Otro transeúnte", "Che, al menos tiene actitud..."),
                new Line("Narrador", "Algunos pasan de largo. Otros se frenan a escuchar. Alcanza con que uno se frene.")
            });

            dialogues[3] = WriteDialogue("Dialogue_04", portrait, "¿Qué le respondés al purista?", new[]
            {
                new DialogueChoice { label = "Con humor", variable = ChoiceVariable.Difficulty, value = -1 },
                new DialogueChoice { label = "Con una canción", variable = ChoiceVariable.Difficulty, value = 0 },
                new DialogueChoice { label = "Más fuerte todavía", variable = ChoiceVariable.Difficulty, value = 1 }
            }, new[]
            {
                new Line("Narrador", "Las escalinatas de la Facultad de Medicina: buen eco, cero permisos y público con apuntes bajo el brazo."),
                new Line("Purista", "Eso no es punk de verdad. Falta mugre y sobra entusiasmo."),
                new Line("Dios Punk", "El punk es hacerlo vos mismo. Hasta el cartel lo pinté yo.", true),
                new Line("Amigo", "Los volantes quedaron fotocopiados torcidos."),
                new Line("Dios Punk", "Mejor. Así se nota que están hechos a mano.", true),
                new Line("Narrador", "Sin sellos, sin productores, sin permiso: autogestión pura.")
            });

            dialogues[4] = WriteDialogue("Dialogue_05", portrait, "¿Cómo encarás esta canción?", new[]
            {
                new DialogueChoice { label = "Paso a paso", variable = ChoiceVariable.Difficulty, value = -1 },
                new DialogueChoice { label = "Con todo", variable = ChoiceVariable.Difficulty, value = 0 },
                new DialogueChoice { label = "Sin red", variable = ChoiceVariable.Difficulty, value = 1 }
            }, new[]
            {
                new Line("Narrador", "No todo el ruido viene de afuera. A veces el más difícil está adentro."),
                new Line("Dios Punk", "Hay días en que cuesta hasta levantar la guitarra.", true),
                new Line("Amigo", "Pero igual la levantás."),
                new Line("Dios Punk", "Porque si me quedo callado, gana el silencio. Así que... a tocar.", true),
                new Line("Narrador", "Esta es la canción más larga. Y también la más tuya.")
            });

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
