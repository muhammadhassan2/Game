using UnityEngine;

namespace Shooter
{
    /// <summary>
    /// Player level. Kills, cleared waves and finished missions give experience;
    /// each level unlocks a permanent bonus for the campaign and survival mode. Saved between sessions.
    /// </summary>
    public static class Progression
    {
        public const int MaxLevel = 12;

        // Levels at which each bonus arrives.
        public const int ExtendedMagazines = 2;
        public const int ExtraGrenade = 3;
        public const int SteadyGrip = 4;
        public const int MarksmanFromStart = 5;
        public const int ToughnessOne = 6;
        public const int FastHands = 7;
        public const int AkFromStart = 8;
        public const int Engineer = 9;
        public const int LauncherFromStart = 10;
        public const int ToughnessTwo = 12;

        private const string Key = "Kingfisher.XP";
        private static int xp = -1;

        private static readonly string[] names =
        {
            "", "", // Levels 0 and 1 unlock nothing.
            "Extended magazines  (+25% rounds)",
            "Extra grenade  (carry one more)",
            "Steady grip  (-20% recoil)",
            "Marksman Rifle from the start",
            "Toughness  (+25 health)",
            "Fast hands  (-20% reload time)",
            "AK-74 from the start",
            "Engineer  (+50 building materials)",
            "Rocket Launcher from the start",
            "",
            "Toughness II  (+25 health)",
        };

        public static int XP
        {
            get
            {
                if (xp < 0) xp = PlayerPrefs.GetInt(Key, 0);
                return xp;
            }
        }

        /// <summary>Total experience needed to reach a level.</summary>
        public static int XpForLevel(int level)
        {
            return 150 * (level - 1) * level;
        }

        public static int Level
        {
            get
            {
                int level = 1;
                while (level < MaxLevel && XP >= XpForLevel(level + 1)) level++;
                return level;
            }
        }

        /// <summary>How far through the current level the player is, 0 to 1.</summary>
        public static float LevelProgress
        {
            get
            {
                int level = Level;
                if (level >= MaxLevel) return 1f;
                int from = XpForLevel(level), to = XpForLevel(level + 1);
                return Mathf.Clamp01((XP - from) / (float)(to - from));
            }
        }

        public static bool Has(int level)
        {
            return Level >= level;
        }

        /// <summary>What a level unlocks, or an empty string.</summary>
        public static string UnlockAt(int level)
        {
            return level >= 0 && level < names.Length ? names[level] : "";
        }

        public static void Add(int amount)
        {
            if (amount <= 0) return;
            int before = Level;
            xp = XP + amount;
            PlayerPrefs.SetInt(Key, xp);
            int now = Level;
            if (now <= before) return;

            PlayerPrefs.Save();
            GameManager game = GameManager.Instance;
            if (game == null) return;
            string unlock = UnlockAt(now);
            game.ShowBanner("LEVEL " + now + (unlock.Length > 0 ? "   -   " + unlock.ToUpper() : ""));
            game.Notify("New bonus applies from your next deployment");
            Effects.Play2D(Effects.KillClip, 0.7f, 0.5f);
        }

        public static void Save()
        {
            PlayerPrefs.Save();
        }
    }
}
