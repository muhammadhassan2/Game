using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Shooter
{
    /// <summary>Player options, saved between sessions and applied to the running game.</summary>
    public static class GameSettings
    {
        public static float Sensitivity = 1f;      // Multiplier on the default mouse speed.
        public static bool InvertY;
        public static float FieldOfView = 75f;
        public static float MasterVolume = 1f;
        public static float MusicVolume = 0.5f;
        public static int Quality = 1;              // 0 = performance, 1 = balanced, 2 = quality.
        public static bool Fullscreen;

        public static readonly string[] QualityNames = { "PERFORMANCE", "BALANCED", "QUALITY" };
        private const float BaseSensitivity = 0.11f;
        private static bool loaded;

        public static void Load()
        {
            if (loaded) return;
            loaded = true;
            Sensitivity = PlayerPrefs.GetFloat("Settings.Sensitivity", 1f);
            InvertY = PlayerPrefs.GetInt("Settings.InvertY", 0) == 1;
            FieldOfView = PlayerPrefs.GetFloat("Settings.Fov", 75f);
            MasterVolume = PlayerPrefs.GetFloat("Settings.MasterVolume", 1f);
            MusicVolume = PlayerPrefs.GetFloat("Settings.MusicVolume", 0.5f);
            Quality = Mathf.Clamp(PlayerPrefs.GetInt("Settings.Quality", 1), 0, 2);
            Fullscreen = PlayerPrefs.GetInt("Settings.Fullscreen", Screen.fullScreen ? 1 : 0) == 1;
        }

        public static void Save()
        {
            PlayerPrefs.SetFloat("Settings.Sensitivity", Sensitivity);
            PlayerPrefs.SetInt("Settings.InvertY", InvertY ? 1 : 0);
            PlayerPrefs.SetFloat("Settings.Fov", FieldOfView);
            PlayerPrefs.SetFloat("Settings.MasterVolume", MasterVolume);
            PlayerPrefs.SetFloat("Settings.MusicVolume", MusicVolume);
            PlayerPrefs.SetInt("Settings.Quality", Quality);
            PlayerPrefs.SetInt("Settings.Fullscreen", Fullscreen ? 1 : 0);
            PlayerPrefs.Save();
        }

        public static void ResetToDefaults()
        {
            Sensitivity = 1f;
            InvertY = false;
            FieldOfView = 75f;
            MasterVolume = 1f;
            MusicVolume = 0.5f;
            Quality = 1;
        }

        /// <summary>Pushes the current values into the player, weapons, audio and renderer.</summary>
        public static void Apply()
        {
            if (PlayerController.Instance != null)
            {
                PlayerController.Instance.mouseSensitivity = BaseSensitivity * Sensitivity;
                PlayerController.Instance.invertY = InvertY;
            }
            if (WeaponController.Instance != null) WeaponController.Instance.baseFov = FieldOfView;

            AudioListener.volume = MasterVolume;
            if (GameAudio.Instance != null) GameAudio.Instance.SetMusicVolume(MusicVolume);

            // Graphics presets tuned for integrated graphics: resolution scale and shadow reach.
            UniversalRenderPipelineAsset urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (urp != null)
            {
                float[] renderScale = { 0.7f, 0.85f, 1f };
                float[] shadowDistance = { 22f, 40f, 65f };
                urp.renderScale = renderScale[Quality];
                urp.shadowDistance = shadowDistance[Quality];
            }

            if (!Application.isEditor && Screen.fullScreen != Fullscreen)
            {
                if (Fullscreen) Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.FullScreenWindow);
                else Screen.SetResolution(1280, 720, FullScreenMode.Windowed);
            }
        }
    }
}
