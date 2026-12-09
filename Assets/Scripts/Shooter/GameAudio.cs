using UnityEngine;

namespace Shooter
{
    /// <summary>
    /// Holds the recorded sound files. Any clip left empty falls back to the generated
    /// placeholder sound in <see cref="Effects"/>. Also plays the forest ambience and menu music.
    /// </summary>
    public class GameAudio : MonoBehaviour
    {
        public static GameAudio Instance { get; private set; }

        [Header("Weapons")]
        public AudioClip rifleShot;
        public AudioClip pistolShot;
        public AudioClip enemyShot;
        public AudioClip reload;
        public AudioClip explosion;
        public AudioClip akShot;
        public AudioClip heavyShot;
        public AudioClip rocketLaunch;
        public AudioClip[] explosions;

        [Header("Vehicles")]
        public AudioClip helicopterRotor;

        [Header("Movement and impacts")]
        public AudioClip[] footsteps;
        public AudioClip[] ricochets;
        public AudioClip impact;
        public AudioClip bodyFall;

        [Header("Interface")]
        public AudioClip uiClick;

        [Header("Loops")]
        public AudioClip forestAmbience;
        public AudioClip menuMusic;
        [Range(0f, 1f)] public float ambienceVolume = 0.45f;
        [Range(0f, 1f)] public float musicVolume = 0.5f;

        private AudioSource ambienceSource;
        private AudioSource musicSource;
        private float musicTarget;
        private bool menuMusicOn;

        private void Awake()
        {
            Instance = this;
            Effects.RealShot = rifleShot;
            Effects.RealPistolShot = pistolShot;
            Effects.RealEnemyShot = enemyShot != null ? enemyShot : rifleShot;
            Effects.RealReload = reload;
            Effects.RealExplosion = explosion;
            Effects.RealAkShot = akShot;
            Effects.RealHeavyShot = heavyShot;
            Effects.RealRocketLaunch = rocketLaunch;
            Effects.RealExplosions = explosions;
            Effects.RealRotor = helicopterRotor;
            Effects.RealClick = uiClick;
            Effects.RealFootsteps = footsteps;
            Effects.RealRicochets = ricochets;
            Effects.RealImpact = impact;
            Effects.RealBodyFall = bodyFall;

            ambienceSource = CreateLoop("Forest Ambience", forestAmbience, ambienceVolume);
            musicSource = CreateLoop("Menu Music", menuMusic, 0f);
        }

        private AudioSource CreateLoop(string sourceName, AudioClip clip, float volume)
        {
            GameObject child = new GameObject(sourceName);
            child.transform.SetParent(transform, false);
            AudioSource source = child.AddComponent<AudioSource>();
            source.clip = clip;
            source.loop = true;
            source.spatialBlend = 0f;
            source.volume = volume;
            source.playOnAwake = false;
            source.ignoreListenerPause = true;
            if (clip != null) source.Play();
            return source;
        }

        /// <summary>Fades the menu music in on menus and out during missions.</summary>
        public void SetMenuMusic(bool on)
        {
            menuMusicOn = on;
            musicTarget = on ? musicVolume : 0f;
        }

        /// <summary>Changes the music level from the settings screen.</summary>
        public void SetMusicVolume(float volume)
        {
            musicVolume = Mathf.Clamp01(volume);
            musicTarget = menuMusicOn ? musicVolume : 0f;
        }

        private void Update()
        {
            if (musicSource != null)
                musicSource.volume = Mathf.MoveTowards(musicSource.volume, musicTarget, Time.unscaledDeltaTime * 0.5f);
        }
    }
}
