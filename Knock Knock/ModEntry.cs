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

            if (Game1.player.HasTownKey) return;

            if (Game1.dialogueUp || Game1.activeClickableMenu != null) return;

            GameLocation currentLoc = Game1.currentLocation;
            if (currentLoc == null) return;

            if (IsBlacklistedMap(currentLoc.Name)) return;

            if (TryGetTargetWarp(currentLoc, e, out string targetMap, out Vector2 exactDoorTile))
            {
                targetMap = FixLocationNameAlias(targetMap);

                if (IsBlacklistedMap(targetMap)) return;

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

                GameLocation targetLoc = Game1.getLocationFromName(targetMap);
                if (targetLoc == null || targetLoc.IsOutdoors) return;

                var villagers = targetLoc.characters.Where(c => c.IsVillager).ToList();
                if (villagers.Count == 0) return;

                Helper.Input.Suppress(e.Button);

                int currentTime = Game1.timeOfDay;
                var awakeVillagers = villagers.Where(v => !IsNpcSleeping(v, currentTime)).ToList();

                if (currentTime >= Config.MaxTime || awakeVillagers.Count == 0)
                {
                    Game1.drawObjectDialogue(Helper.Translation.Get("knock_knock.sleeping"));
                    return;
                }

                NPC speaker = awakeVillagers[Game1.random.Next(awakeVillagers.Count)];

                string weather = (Game1.isRaining || Game1.isSnowing || Game1.isLightning) ? "rainy" : "sunny";
                string timePhase = "morning";
                if (currentTime >= 2000) timePhase = "night";
                else if (currentTime >= 1800) timePhase = "evening";
                else if (currentTime >= 1200) timePhase = "afternoon";

                string dynamicKey = $"knock_knock.welcome.{weather}_{timePhase}";
                Translation trans = Helper.Translation.Get(dynamicKey, new { playername = Game1.player.Name });
                if (!trans.HasValue())
                {
                    trans = Helper.Translation.Get("knock_knock.welcome", new { playername = Game1.player.Name });
                }
                string rawWelcomeMsg = trans.ToString();
                string[] msgOptions = rawWelcomeMsg.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
                string selectedMsg = msgOptions[Game1.random.Next(msgOptions.Length)];
                string welcomeMsg = selectedMsg.Replace("\n", "").Replace("\r", "").Replace("^", "").Trim();

                RestorationStack = new Stack<Dialogue>(speaker.CurrentDialogue.Reverse());
                speaker.CurrentDialogue.Clear();
                RestorationNPC = speaker;

                speaker.CurrentDialogue.Push(new Dialogue(speaker, null, welcomeMsg));
                Game1.drawDialogue(speaker);

                AwaitingEntryLocation = targetMap;
                AwaitingEntryExteriorMap = currentLoc.Name;
                AwaitingEntryTile = exactDoorTile;
            }
        }

        private string FixLocationNameAlias(string name)
        {
            if (string.IsNullOrEmpty(name))
                return name;

            if (name.Equals("Trailer", StringComparison.OrdinalIgnoreCase))
            {
                if (Game1.getLocationFromName("Trailer_Big") != null)
                    return "Trailer_Big";
            }
            if (name.Equals("2 River Road", StringComparison.OrdinalIgnoreCase))
            {
                if (Game1.getLocationFromName("Trailer_Big") != null)
                    return "Trailer_Big";
                return "Trailer";
            }

            return name;
        }

        private bool IsBlacklistedMap(string mapName)
        {
            if (string.IsNullOrEmpty(mapName)) return true;
            string lower = mapName.ToLower();
            return lower.Contains("farm")
                || lower.Contains("cave")
                || lower.Contains("greenhouse")
                || lower.Contains("cellar")
                || lower.Contains("underground")
                || lower.Contains("mine");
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
                RestorationNPC.CurrentDialogue.Clear();
                if (RestorationStack != null)
                {
                    foreach (var d in RestorationStack)
                    {
                        RestorationNPC.CurrentDialogue.Push(d);
                    }
                }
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

            bool isClosedToday = false;
            string dayOfWeek = Game1.shortDayNameFromDayOfSeason(Game1.dayOfMonth);

            switch (locationName)
            {
                case "SeedShop":
                    closeTime = 1800;
                    if (dayOfWeek == "Wed" && !Game1.MasterPlayer.hasCompletedCommunityCenter() && !Game1.MasterPlayer.eventsSeen.Contains("191393"))
                    {
                        isClosedToday = true;
                    }
                    break;
                case "ScienceHouse": closeTime = 1700; break;
                case "AnimalShop": closeTime = 1600; break;
                case "Blacksmith":
                    closeTime = 1600;
                    if (dayOfWeek == "Fri" && Game1.MasterPlayer.hasCompletedCommunityCenter())
                    {
                        isClosedToday = true;
                    }
                    break;
                case "Hospital": closeTime = 1500; break;
                case "ArchaeologyHouse": closeTime = 1800; openTime = 800; break;
                case "Saloon": closeTime = 2400; openTime = 1200; break;
                case "ManorHouse": closeTime = 2200; openTime = 830; break;
                case "WizardHouse": closeTime = 2300; openTime = 600; break;
                case "AdventureGuild": closeTime = 2200; openTime = 1400; break;
            }

            if (isClosedToday) return true;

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