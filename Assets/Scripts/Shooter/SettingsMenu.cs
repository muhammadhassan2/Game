using UnityEngine;

namespace Shooter
{
    /// <summary>
    /// Settings screen, shown on top of whichever menu opened it (home page, pause menu or
    /// the multiplayer match menu). While it is open, those menus skip drawing.
    /// </summary>
    public class SettingsMenu : MonoBehaviour
    {
        public static bool IsOpen { get; private set; }

        private GUIStyle titleStyle, bodyStyle, smallStyle, buttonStyle, valueStyle;
        private Texture2D white;
        private static readonly Color Accent = new Color(1f, 0.62f, 0.16f);

        public static void Open()
        {
            GameSettings.Load();
            IsOpen = true;
        }

        private static void CloseAndSave()
        {
            IsOpen = false;
            GameSettings.Save();
            GameSettings.Apply();
        }

        private void Start()
        {
            GameSettings.Load();
            GameSettings.Apply();
        }

        private void EnsureStyles()
        {
            if (titleStyle != null) return;
            white = Texture2D.whiteTexture;
            MissionManager missions = MissionManager.Instance;
            Font title = missions != null ? missions.titleFont : null;
            Font body = missions != null ? missions.bodyFont : null;
            titleStyle = new GUIStyle(GUI.skin.label) { font = title, fontSize = 54, wordWrap = false };
            titleStyle.normal.textColor = Color.white;
            bodyStyle = new GUIStyle(GUI.skin.label) { font = body, fontSize = 30, wordWrap = false, alignment = TextAnchor.MiddleLeft };
            bodyStyle.normal.textColor = Color.white;
            smallStyle = new GUIStyle(bodyStyle) { fontSize = 24 };
            valueStyle = new GUIStyle(bodyStyle) { alignment = TextAnchor.MiddleRight };
            buttonStyle = new GUIStyle(bodyStyle) { fontSize = 34 };
        }

        private void Fill(Rect rect, Color colour)
        {
            Color previous = GUI.color;
            GUI.color = colour;
            GUI.DrawTexture(rect, white);
            GUI.color = previous;
        }

        private void Text(Rect rect, string text, GUIStyle style, Color colour)
        {
            Color previous = GUI.color;
            GUI.color = colour;
            GUI.Label(rect, text, style);
            GUI.color = previous;
        }

        private bool Button(Rect rect, string label, bool highlighted = false)
        {
            bool hover = rect.Contains(Event.current.mousePosition);
            Fill(rect, hover || highlighted ? new Color(Accent.r, Accent.g, Accent.b, hover ? 0.92f : 0.55f) : new Color(1f, 1f, 1f, 0.08f));
            Fill(new Rect(rect.x, rect.y, 6f, rect.height), Accent);
            Text(new Rect(rect.x + 24f, rect.y, rect.width - 30f, rect.height), label, buttonStyle, hover ? new Color(0.08f, 0.08f, 0.08f) : Color.white);
            if (GUI.Button(rect, GUIContent.none, GUIStyle.none))
            {
                Effects.Play2D(Effects.ClickClip, 0.6f);
                return true;
            }
            return false;
        }

        /// <summary>A labelled slider row. Returns the new value.</summary>
        private float Slider(float y, string label, float value, float min, float max, string shown)
        {
            Text(new Rect(120, y, 420, 50), label, bodyStyle, new Color(1f, 1f, 1f, 0.85f));
            Rect track = new Rect(560, y + 20, 520, 10);
            Fill(track, new Color(1f, 1f, 1f, 0.18f));
            float t = Mathf.InverseLerp(min, max, value);
            Fill(new Rect(track.x, track.y, track.width * t, track.height), Accent);
            Fill(new Rect(track.x + track.width * t - 7, track.y - 10, 14, 30), Color.white);
            // An invisible standard slider on top handles the dragging.
            Color previous = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, 0f);
            float result = GUI.HorizontalSlider(new Rect(track.x, y + 5, track.width, 40), value, min, max);
            GUI.color = previous;
            Text(new Rect(1100, y, 160, 50), shown, valueStyle, Color.white);
            return result;
        }

        private void OnGUI()
        {
            if (!IsOpen) return;
            EnsureStyles();
            GUI.depth = -100;
            float scale = Screen.height / 1080f;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
            float width = Screen.width / scale;

            Fill(new Rect(0, 0, width, 1080), new Color(0.02f, 0.03f, 0.03f, 0.93f));
            Text(new Rect(116, 70, 900, 36), "KINGFISHER PROTOCOL", smallStyle, Accent);
            Text(new Rect(112, 105, 900, 80), "SETTINGS", titleStyle, Color.white);

            float y = 230f;
            Text(new Rect(120, y - 46, 400, 36), "CONTROLS", smallStyle, Accent);
            GameSettings.Sensitivity = Slider(y, "Mouse sensitivity", GameSettings.Sensitivity, 0.2f, 3f, GameSettings.Sensitivity.ToString("0.00") + " x");
            y += 64f;
            Text(new Rect(120, y, 420, 50), "Invert vertical look", bodyStyle, new Color(1f, 1f, 1f, 0.85f));
            if (Button(new Rect(560, y, 200, 52), GameSettings.InvertY ? "ON" : "OFF", GameSettings.InvertY)) GameSettings.InvertY = !GameSettings.InvertY;
            y += 64f;
            GameSettings.FieldOfView = Slider(y, "Field of view", GameSettings.FieldOfView, 60f, 100f, Mathf.RoundToInt(GameSettings.FieldOfView) + " deg");

            y += 110f;
            Text(new Rect(120, y - 46, 400, 36), "SOUND", smallStyle, Accent);
            GameSettings.MasterVolume = Slider(y, "Master volume", GameSettings.MasterVolume, 0f, 1f, Mathf.RoundToInt(GameSettings.MasterVolume * 100f) + " %");
            y += 64f;
            GameSettings.MusicVolume = Slider(y, "Music volume", GameSettings.MusicVolume, 0f, 1f, Mathf.RoundToInt(GameSettings.MusicVolume * 100f) + " %");

            y += 110f;
            Text(new Rect(120, y - 46, 400, 36), "GRAPHICS", smallStyle, Accent);
            Text(new Rect(120, y, 420, 50), "Quality", bodyStyle, new Color(1f, 1f, 1f, 0.85f));
            for (int i = 0; i < GameSettings.QualityNames.Length; i++)
                if (Button(new Rect(560 + i * 250, y, 235, 52), GameSettings.QualityNames[i], GameSettings.Quality == i)) GameSettings.Quality = i;
            y += 64f;
            Text(new Rect(120, y, 420, 50), "Fullscreen", bodyStyle, new Color(1f, 1f, 1f, 0.85f));
            if (Button(new Rect(560, y, 200, 52), GameSettings.Fullscreen ? "ON" : "OFF", GameSettings.Fullscreen)) GameSettings.Fullscreen = !GameSettings.Fullscreen;
            Text(new Rect(780, y, 700, 50), "Performance runs fastest; Quality looks sharpest.", smallStyle, new Color(1f, 1f, 1f, 0.5f));

            // Live preview of sound and look sensitivity while the sliders move.
            AudioListener.volume = GameSettings.MasterVolume;
            if (GameAudio.Instance != null) GameAudio.Instance.SetMusicVolume(GameSettings.MusicVolume);

            if (Button(new Rect(120, 930, 360, 70), "SAVE AND BACK")) CloseAndSave();
            if (Button(new Rect(500, 930, 360, 70), "RESET DEFAULTS")) GameSettings.ResetToDefaults();

            GUI.matrix = Matrix4x4.identity;
        }
    }
}
