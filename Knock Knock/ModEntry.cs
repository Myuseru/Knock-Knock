using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Menus;

namespace KnockKnock
{
    public class ModEntry : Mod
    {
        public ModConfig Config { get; private set; }

        private string AwaitingEntryLocation = null;
        private string AwaitingEntryExteriorMap = null;
        private Vector2 AwaitingEntryTile = Vector2.Zero;

        private bool HadTownKey = false;
        private bool TownKeyFaked = false;

        private NPC RestorationNPC = null;
        private Stack<Dialogue> RestorationStack = null;

        public override void Entry(IModHelper helper)
        {
            Config = helper.ReadConfig<ModConfig>();

            helper.Events.GameLoop.GameLaunched += OnGameLaunched;
            helper.Events.Input.ButtonPressed += OnButtonPressed;
            helper.Events.GameLoop.UpdateTicked += OnUpdateTicked;
        }

        private void OnGameLaunched(object sender, GameLaunchedEventArgs e)
        {
            var configMenu = Helper.ModRegistry.GetApi<IGenericModConfigMenuApi>("spacechase0.GenericModConfigMenu");
            if (configMenu == null) return;

            configMenu.Register(
                mod: ModManifest,
                reset: () => Config = new ModConfig(),
                save: () => Helper.WriteConfig(Config)
            );

            configMenu.AddBoolOption(
                mod: ModManifest,
                getValue: () => Config.Enabled,
                setValue: value => Config.Enabled = value,
                name: () => Helper.Translation.Get("config.enabled.name"),
                tooltip: () => Helper.Translation.Get("config.enabled.description")
            );

            configMenu.AddNumberOption(
                mod: ModManifest,
                getValue: () => Config.MaxTime,
                setValue: value => Config.MaxTime = value,
                name: () => Helper.Translation.Get("config.max_time.name"),
                tooltip: () => Helper.Translation.Get("config.max_time.description"),
                min: 600,
                max: 2600,
                interval: 100
            );
        }

        private void OnButtonPressed(object sender, ButtonPressedEventArgs e)
        {
            if (!Context.IsWorldReady) return;
            if (!Config.Enabled) return;
            if (!e.Button.IsActionButton()) return;

            if (Game1.dialogueUp || Game1.activeClickableMenu != null) return;

            GameLocation currentLoc = Game1.currentLocation;

            if (TryGetTargetWarp(currentLoc, e, out string targetMap, out Vector2 exactDoorTile))
            {
                if (!IsOutsideBusinessHours(targetMap)) return;

                if (AwaitingEntryLocation == targetMap && currentLoc.Name == AwaitingEntryExteriorMap)
                {
                    HadTownKey = Game1.player.HasTownKey;
                    if (!HadTownKey)
                    {
                        Game1.player.HasTownKey = true;
                        TownKeyFaked = true;
                    }
                    return;
                }

                Helper.Input.Suppress(e.Button);

                GameLocation targetLoc = Game1.getLocationFromName(targetMap);
                if (targetLoc == null || targetLoc.IsOutdoors) return;

                var villagers = targetLoc.characters.Where(c => c.IsVillager).ToList();

                if (villagers.Count == 0)
                {
                    Game1.drawObjectDialogue(Helper.Translation.Get("knock_knock.empty"));
                    return;
                }

                int currentTime = Game1.timeOfDay;
                var awakeVillagers = villagers.Where(v => !IsNpcSleeping(v, currentTime)).ToList();

                if (currentTime >= Config.MaxTime || awakeVillagers.Count == 0)
                {
                    Game1.drawObjectDialogue(Helper.Translation.Get("knock_knock.sleeping"));
                    return;
                }

                NPC speaker = awakeVillagers[Game1.random.Next(awakeVillagers.Count)];

                string welcomeMsg = GetContextualWelcome(currentTime, Game1.player.Name);

                RestorationStack = speaker.CurrentDialogue;
                RestorationNPC = speaker;
                speaker.CurrentDialogue = new Stack<Dialogue>();

                speaker.CurrentDialogue.Push(new Dialogue(speaker, null, welcomeMsg));
                Game1.drawDialogue(speaker);

                AwaitingEntryLocation = targetMap;
                AwaitingEntryExteriorMap = currentLoc.Name;
                AwaitingEntryTile = exactDoorTile;
            }
        }

        private string GetContextualWelcome(int currentTime, string playerName)
        {
            bool isBadWeather = Game1.isRaining || Game1.isSnowing || Game1.isLightning;
            string timePeriod;

            if (currentTime >= 600 && currentTime < 1200)
                timePeriod = "morning";
            else if (currentTime >= 1200 && currentTime < 1700)
                timePeriod = "afternoon";
            else if (currentTime >= 2200)
                timePeriod = "night";
            else
                timePeriod = "evening";

            string weatherStr = isBadWeather ? "rainy" : "sunny";
            string translationKey = $"knock_knock.welcome.{weatherStr}_{timePeriod}";

            string rawText = Helper.Translation.Get(translationKey, new { playername = playerName }).ToString();

            if (rawText.StartsWith("[") && rawText.EndsWith("]"))
            {
                rawText = Helper.Translation.Get("knock_knock.welcome.default", new { playername = playerName }).ToString();
            }

            string[] messages = rawText.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);

            string finalMsg = messages[Game1.random.Next(messages.Length)]
                              .Replace("\n", "").Replace("\r", "").Replace("^", "").Trim();

            return finalMsg;
        }

        private bool IsNpcSleeping(NPC npc, int currentTime)
        {
            if (npc.isSleeping.Value) return true;

            string name = npc.Name;

            if (currentTime < 900)
            {
                if (name == "Sebastian" && currentTime < 900) return true;
                HashSet<string> youthAndKids = new HashSet<string> { "Abigail", "Haley", "Alex", "Sam", "Shane", "Maru", "Jas", "Vincent" };
                if (youthAndKids.Contains(name) && currentTime < 800) return true;
                HashSet<string> earlyBirds = new HashSet<string> { "Pierre", "Lewis", "Harvey", "Linus", "Willy", "George", "Evelyn" };
                if (!earlyBirds.Contains(name) && currentTime < 700) return true;
                return false;
            }

            if ((name == "Jas" || name == "Vincent") && currentTime >= 1900) return true;
            if ((name == "George" || name == "Evelyn" || name == "Linus") && currentTime >= 2000) return true;
            HashSet<string> nightOwls = new HashSet<string> { "Abigail", "Sebastian", "Sam", "Shane", "Wizard" };
            if (nightOwls.Contains(name)) return currentTime >= 2400;

            return currentTime >= 2200;
        }

        private void OnUpdateTicked(object sender, UpdateTickedEventArgs e)
        {
            if (RestorationNPC != null && Game1.activeClickableMenu == null && !Game1.dialogueUp)
            {
                RestorationNPC.CurrentDialogue = RestorationStack;
                RestorationNPC = null;
                RestorationStack = null;
            }

            if (TownKeyFaked)
            {
                Game1.player.HasTownKey = HadTownKey;
                TownKeyFaked = false;
            }

            if (AwaitingEntryLocation != null)
            {
                if (!Context.IsWorldReady ||
                    Game1.currentLocation?.Name != AwaitingEntryExteriorMap ||
                    Vector2.Distance(Game1.player.Tile, AwaitingEntryTile) > 10.0f)
                {
                    AwaitingEntryLocation = null;
                    AwaitingEntryExteriorMap = null;
                    AwaitingEntryTile = Vector2.Zero;
                }
            }
        }

        private bool TryGetTargetWarp(GameLocation currentLoc, ButtonPressedEventArgs e, out string targetMap, out Vector2 exactDoorTile)
        {
            targetMap = null;
            exactDoorTile = Vector2.Zero;

            Vector2 grabTile = Game1.player.GetGrabTile();
            Vector2 cursorTile = e.Cursor.GrabTile;
            Vector2 playerTile = Game1.player.Tile;

            HashSet<Vector2> checkTiles = new HashSet<Vector2>
            {
                grabTile, grabTile + new Vector2(0, 1), grabTile + new Vector2(0, -1),
                cursorTile, cursorTile + new Vector2(0, 1), cursorTile + new Vector2(0, -1),
                playerTile, playerTile + new Vector2(0, -1)
            };

            foreach (Vector2 tile in checkTiles)
            {
                Warp warp = currentLoc.warps.FirstOrDefault(w => w.X == (int)tile.X && w.Y == (int)tile.Y);
                if (warp != null)
                {
                    targetMap = warp.TargetName;
                    exactDoorTile = tile;
                    return true;
                }

                string actionProp = currentLoc.doesTileHaveProperty((int)tile.X, (int)tile.Y, "Action", "Buildings");
                if (!string.IsNullOrEmpty(actionProp))
                {
                    string[] parts = actionProp.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 4 && (parts[0].Contains("Warp") || parts[0].Contains("Door")))
                    {
                        targetMap = parts[3];
                        exactDoorTile = tile;
                        return true;
                    }
                }
            }
            return false;
        }

        private bool IsOutsideBusinessHours(string locationName)
        {
            int time = Game1.timeOfDay;
            int openTime = 900;
            int closeTime = 2000;

            switch (locationName)
            {
                case "SeedShop": closeTime = 1800; break;
                case "ScienceHouse": closeTime = 1700; break;
                case "AnimalShop": closeTime = 1600; break;
                case "Blacksmith": closeTime = 1600; break;
                case "Hospital": closeTime = 1500; break;
            }

            return time < openTime || time >= closeTime;
        }
    }

    public interface IGenericModConfigMenuApi
    {
        void Register(IManifest mod, Action reset, Action save, bool titleScreenOnly = false);
        void AddBoolOption(IManifest mod, Func<bool> getValue, Action<bool> setValue, Func<string> name, Func<string> tooltip = null, string fieldId = null);
        void AddNumberOption(IManifest mod, Func<int> getValue, Action<int> setValue, Func<string> name, Func<string> tooltip = null, int? min = null, int? max = null, int? interval = null, Func<int, string> formatValue = null, string fieldId = null);
    }
}
