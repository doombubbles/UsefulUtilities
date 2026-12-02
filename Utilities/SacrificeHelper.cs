using System;
using System.Collections.Generic;
using System.Linq;
using BTD_Mod_Helper;
using BTD_Mod_Helper.Api.Components;
using BTD_Mod_Helper.Api.Enums;
using BTD_Mod_Helper.Api.ModOptions;
using BTD_Mod_Helper.Api.Towers;
using HarmonyLib;
using Il2Cpp;
using Il2CppAssets.Scripts.Data.ParagonData;
using Il2CppAssets.Scripts.Models.Towers;
using Il2CppAssets.Scripts.Models.Towers.Behaviors;
using Il2CppAssets.Scripts.Simulation.Towers;
using Il2CppAssets.Scripts.Simulation.Towers.Behaviors;
using Il2CppAssets.Scripts.Unity.Bridge;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.TowerSelectionMenu;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.TowerSelectionMenu.TowerSelectionMenuThemes;
using Il2CppAssets.Scripts.Unity.UI_New.Popups;
using Il2CppAssets.Scripts.Unity.UI_New.Utils;
using Il2CppTMPro;
using UnityEngine;
using static BTD_Mod_Helper.Api.Enums.VanillaSprites;
using Il2CppAssets.Scripts.Models.Towers.Upgrades;
using Il2CppAssets.Scripts.Models.TowerSets;
using Il2CppSystem.IO;

#if USEFUL_UTILITIES
namespace UsefulUtilities.Utilities;
#else
namespace SacrificeHelper;
#endif

#if USEFUL_UTILITIES
using Il2CppAssets.Scripts.Unity;

public class SacrificeHelper : UsefulUtility
#else
using BTD_Mod_Helper.Api.Helpers;
using Il2CppAssets.Scripts.Unity;
using BTD_Mod_Helper.Api.Data;
using Il2CppAssets.Scripts.Models;

public class SacrificeHelperUtility : IModSettings
#endif
{
#if USEFUL_UTILITIES
    protected override string Icon => BloodSacrificeAA;

    protected override bool CreateCategory => true;
#endif

    private static readonly ModSettingBool OldTempleSacrificeInfo = new(false)
    {
        description =
            "Shows the older tower selection menu indicators for how much of each tower category is in range " +
            "of a Sun Temple / True Sun God sacrifice.",
        icon = SunTempleIcon
    };

    private static readonly ModSettingBool OldParagonSacrificeInfo = new(false)
    {
        description =
            "Shows the older tower selection menu indicators for what degree a Paragon sacrifice will be, " +
            "and also how much power is coming from each source.",
        icon = PerfectParagonIcon
    };

    private static readonly ModSettingBool AlwaysShowParagonDegreePrediction = new(true)
    {
        description =
            "Always shows the predicted Paragon degree on the Paragon confirmation popup, " +
            "even without the Degrees of Insight Monkey Knowledge.",
        icon = KnowledgeIcon
    };

    private static readonly ModSettingBool UncappedParagonDegreePrediction = new(true)
    {
        description =
            "Lets the Paragon degree prediction show the true resulting degree, " +
            "instead of capping it at the highest degree you've previously achieved for that Paragon.",
        icon = ParagonIcon
    };

    private static readonly ModSettingBool AlwaysShowTemplePrediction = new(true)
    {
        description =
            "Always shows the contributing sacrifice values on the Sun Temple / True Sun God confirmation popup, " +
            "even without the Sun's Enlightenment Monkey Knowledge.",
        icon = SunTempleIcon
    };

#if !USEFUL_UTILITIES
    public static void UpdateUpgradeCosts(GameModel? gameModel = null)
    {
        gameModel ??= InGame.instance.GetGameModel();

        var templeUpgrade = gameModel.GetUpgrade(UpgradeType.SunTemple);
        var godUpgrade = gameModel.GetUpgrade(UpgradeType.TrueSunGod);
        if (SacrificeHelperMod.templeSacrificesOff)
        {
            Utils.ModifyTemple(templeUpgrade);
            Utils.ModifyGod(godUpgrade);
        }
        else
        {
            Utils.DefaultTemple(templeUpgrade);
            Utils.DefaultGod(godUpgrade);
        }

        foreach (var templeModel in gameModel.GetTowersWithBaseId(TowerType.SuperMonkey).ToArray()
                     .Where(tower => tower.appliedUpgrades?.Contains(UpgradeType.SunTemple) == true &&
                                     !tower.appliedUpgrades.Contains(UpgradeType.TrueSunGod))
                     .Select(tower => tower.GetBehavior<MonkeyTempleModel>()))
        {
            templeModel.towerGroupCount = SacrificeHelperMod.FourCategorySunTemples ? 4 : 3;
        }
    }
#endif


    public class SacrificeHelperTsm : ModVanillaTsmTheme
    {
        public const int InfoWidth = 500;
        public const int InfoHeight = 100;

#if USEFUL_UTILITIES
        private static bool showingExtraTempleInfo;
#else
        // ReSharper disable once InconsistentNaming
        private static bool showingExtraTempleInfo => !SacrificeHelperMod.templeSacrificesOff &&
                                                      SacrificeHelperMod.AutoSacrificeMode == AutoSacrificeMode.Off;
#endif

        private static void ToggleShowingExtraInfo()
        {
#if USEFUL_UTILITIES
            showingExtraTempleInfo = !showingExtraTempleInfo;
#else
            SacrificeHelperMod.templeSacrificesOff = !SacrificeHelperMod.templeSacrificesOff;
#endif
        }

        private static bool showingExtraParagonInfo;

        private ModHelperPanel paragonStuff = null!;
        private ModHelperButton degreeButton = null!;
        private ModHelperText degreeText = null!;
        private ModHelperPanel extraParagonInfo = null!;
        private Il2CppSystem.Collections.Generic.List<ModHelperText> paragonDetails = null!;

        private ModHelperPanel templeStuff = null!;
        private ModHelperButton sacrificeToggle = null!;
        private ModHelperPanel extraSacrificeInfo = null!;
        private Il2CppSystem.Collections.Generic.List<ModHelperText> sacrificeTowerSets = null!;

        public override void SetupTheme(BaseTSMTheme theme)
        {
            if (OldParagonSacrificeInfo)
            {
                CreateParagonStuff(theme);
            }

            CreateTempleStuff(theme);
        }

        private void CreateParagonStuff(BaseTSMTheme theme)
        {
            paragonStuff = theme.gameObject.AddModHelperPanel(new Info("ParagonStuff", InfoPreset.FillParent));
            degreeButton = paragonStuff.AddButton(new Info("ParagonButton", 375, -75, 135),
                UpgradeContainerParagon, new Action(() =>
                {
                    showingExtraParagonInfo = !showingExtraParagonInfo;
                    UpdateExtraInfo();
                }));
            degreeText = degreeButton.AddText(new Info("DegreeText", InfoPreset.FillParent), "0", 60);

            extraParagonInfo = paragonStuff.AddPanel(new Info("ExtraParagonInfo", 50, -50, InfoWidth)
            {
                PivotY = 1
            }, null, RectTransform.Axis.Vertical);
            paragonDetails = ParagonDetail.CreateTexts(extraParagonInfo).ToIl2CppList();
        }

        private void CreateTempleStuff(BaseTSMTheme theme)
        {
            templeStuff = theme.gameObject.AddModHelperPanel(new Info("TempleStuff", InfoPreset.FillParent));
            sacrificeToggle = templeStuff.AddButton(new Info("TempleButton", 375, -75, 120),
                NotificationYellow, new Action(() =>
                {
                    ToggleShowingExtraInfo();
#if !USEFUL_UTILITIES
                    UpdateUpgradeCosts();

                    var menu = theme.GetComponentInParent<TowerSelectionMenu>();

                    for (var i = 0; i < menu.upgradeButtons.Count; i++)
                    {
                        var upgradeButton = menu.upgradeButtons[i]!;
                        upgradeButton.UpdateCost();
                        upgradeButton.UpdateVisuals(i, false);
                    }
#endif
                    UpdateExtraInfo();
                }));
            sacrificeToggle.AddImage(new Info("SacrificeIcon", 80), BuffIconBloodSacrifice);

            extraSacrificeInfo = templeStuff.AddPanel(new Info("ExtraSacrificeInfo", 50, -50, InfoWidth)
            {
                PivotY = 1
            }, null, RectTransform.Axis.Vertical);
            var modHelperTexts = TowerSet.AllMonkeyTowerSets.Enumerate()
                .Select(s => CreateInfoLine(extraSacrificeInfo, s.ToString(), $"MainMenuUiAtlas[{s}Btn]"));
            sacrificeTowerSets = modHelperTexts.ToIl2CppList();
        }

        public override void TowerChanged(BaseTSMTheme theme, TowerToSimulation tower)
        {
            if (tower == null) return;

            if (OldParagonSacrificeInfo)
            {
                UpdateParagonStuff(tower);
            }

            UpdateTempleStuff(tower);

            UpdateExtraInfo();
        }

        private void UpdateParagonStuff(TowerToSimulation tower)
        {
            var canUpgradeToParagon = tower.CanUpgradeToParagon(true);
            paragonStuff.SetActive(canUpgradeToParagon);
            if (canUpgradeToParagon)
            {
                var degree = Utils.GetParagonDegree(tower, out var investmentInfo);
                degreeText.SetText($"{degree}");
                degreeText.Text.color = degree >= 100 ? Color.green : Color.white;

                var details = paragonDetails.ToList();
                for (var i = 0; i < ParagonDetail.AllDetails.Count; i++)
                {
                    ParagonDetail.AllDetails[i].Update(details[i], investmentInfo);
                }
            }
        }

        private void UpdateTempleStuff(TowerToSimulation tower)
        {
            var canUpgradeToTemple = tower.Def.upgrades?.Any(model => model.upgrade == UpgradeType.SunTemple) == true;
            var canUpgradeToGod = tower.Def.upgrades?.Any(model => model.upgrade == UpgradeType.TrueSunGod) == true;
            var canUpgrade = canUpgradeToTemple || canUpgradeToGod;
#if USEFUL_UTILITIES
            templeStuff.SetActive(canUpgrade && OldTempleSacrificeInfo);
#else
            templeStuff.SetActive(canUpgrade);
#endif
            if (canUpgrade && OldTempleSacrificeInfo)
            {
                var worths = Utils.GetTowerWorths(tower.tower);
#if USEFUL_UTILITIES
                var colors = Utils.GetColors(worths, canUpgradeToGod);
#else
                var colors = Utils.GetColors(worths, canUpgradeToGod || SacrificeHelperMod.FourCategorySunTemples);
#endif

                var towerSets = TowerSet.AllMonkeyTowerSets.Enumerate().ToList();
                var details = sacrificeTowerSets.ToList();
                for (var i = 0; i < details.Count; i++)
                {
                    var towerSet = towerSets[i];
                    var detail = details[i];

                    detail.SetText($"${worths[towerSet.ToString()]:N0}");
                    detail.Text.color = colors[towerSet.ToString()];
                }
            }
        }

        private void UpdateExtraInfo()
        {
            if (OldParagonSacrificeInfo)
            {
                extraParagonInfo.SetActive(showingExtraParagonInfo);
            }

            extraSacrificeInfo.SetActive(OldTempleSacrificeInfo && showingExtraTempleInfo);
        }

        private static ModHelperText CreateInfoLine(ModHelperPanel parent, string id, string icon)
        {
            var panel = parent.AddPanel(new Info(id, InfoWidth, InfoHeight), null, RectTransform.Axis.Horizontal, 25);
            panel.AddImage(new Info("Icon", InfoHeight), icon);
            var text = panel.AddText(new Info("Amount", InfoWidth - InfoHeight - 50, InfoHeight), "", 69);
            text.Text.alignment = TextAlignmentOptions.MidlineLeft;
            return text;
        }
    }

    public class ParagonDetail
    {
        public static List<ParagonDetail> AllDetails { get; }

        static ParagonDetail()
        {
            AllDetails =
            [
                new("Money Spent", VanillaSprites.CoinIcon, info => info.powerFromMoneySpent,
                    model => model.maxPowerFromMoneySpent),

                new("Pops / Generated Cash", VanillaSprites.PopIcon, info => info.powerFromPops,
                    model => model.maxPowerFromPops),

                new("Non Tier 5 Upgrades Purchased", VanillaSprites.UpgradeContainerGrey,
                    info => info.powerFromNonTier5Tiers, model => model.maxPowerFromNonTier5Count,
                    image => image.AddText(new Info("Text", InfoPreset.FillParent), "<5", 69)),

                new("Having Tier 5 Towers", VanillaSprites.UpgradeContainerTier5, info => info.powerFromTier5Count,
                    model => model.maxPowerFromTier5Count,
                    image => image.AddText(new Info("Text", InfoPreset.FillParent), "5", 69)),

                new("Geraldo Totems", VanillaSprites.ParagonPowerTotem, info => info.powerFromBonus)
            ];
        }

        public string Name { get; }
        public string Icon { get; }
        public Func<ParagonTower.InvestmentInfo, float> Current { get; }
        public Func<ParagonDegreeDataModel, float>? Max { get; }
        public Action<ModHelperComponent>? ModifyIcon { get; }
        private float current;
        private float max;

        public ParagonDetail
        (
            string name, string icon, Func<ParagonTower.InvestmentInfo, float> current,
            Func<ParagonDegreeDataModel, float>? max = null, Action<ModHelperComponent>? modifyIcon = null
        )
        {
            Name = name;
            Icon = icon;
            Current = current;
            Max = max;
            ModifyIcon = modifyIcon;
        }

        public void Update(ModHelperText text, ParagonTower.InvestmentInfo investmentInfo)
        {
            current = Current(investmentInfo);
            max = Max?.Invoke(InGame.instance.GetGameModel().paragonDegreeDataModel) ?? -1;
            text.SetText($"{current:N0}");
            text.Text.color = max > 0 && current >= max ? Color.green : Color.white;
        }

        public static IEnumerable<ModHelperText> CreateTexts(ModHelperPanel extraParagonInfo) =>
            AllDetails.Select(detail => detail.CreateInfoLine(extraParagonInfo));

        private ModHelperText CreateInfoLine(ModHelperPanel parent)
        {
            var panel = parent.AddPanel(new Info(Name, SacrificeHelperTsm.InfoWidth, SacrificeHelperTsm.InfoHeight),
                null,
                RectTransform.Axis.Horizontal, 25);
            var icon = panel.AddButton(new Info("Icon", SacrificeHelperTsm.InfoHeight), Icon, new Action(() =>
            {
                var message = $"You are getting {current:N0} Paragon Power from {Name}.";
                if (max > 0)
                {
                    message += $" You are {current / max:P0} of the way to the maximum of {max:N0}.";
                }

                PopupScreen.instance.SafelyQueue(screen => screen.ShowOkPopup(message));
            }));
            ModifyIcon?.Invoke(icon);
            var text = panel.AddText(
                new Info("Amount", SacrificeHelperTsm.InfoWidth - SacrificeHelperTsm.InfoHeight - 50,
                    SacrificeHelperTsm.InfoHeight), "", 69);
            text.Text.alignment = TextAlignmentOptions.MidlineLeft;
            return text;
        }
    }


    public static class Utils
    {
#if !USEFUL_UTILITIES
        public static void DefaultTemple(UpgradeModel upgradeModel)
        {
            upgradeModel.confirmation = SacrificeHelperMod.AutoSacrificeMode == AutoSacrificeMode.Off
                ? UpgradeType.SunTemple
                : "";
            var baseCost = Game.instance.model.GetUpgrade(upgradeModel.name).cost;
            upgradeModel.cost = CostHelper.CostForDifficulty(baseCost, InGame.instance) +
                                SacrificeHelperMod.AutoSacrificeMode switch
                                {
                                    AutoSacrificeMode.Off => 0,
                                    AutoSacrificeMode.Sacrifice2222 => 200_000,
                                    _ => 150_000
                                };

        }

        public static void ModifyTemple(UpgradeModel upgradeModel)
        {
            upgradeModel.confirmation = "";
            var baseCost = Game.instance.model.GetUpgrade(upgradeModel.name).cost;
            var mod = SacrificeHelperMod.TempleAlternateCostMod;
            upgradeModel.cost = CostHelper.CostForDifficulty((int) (baseCost * mod), InGame.instance);

        }

        public static void DefaultGod(UpgradeModel upgradeModel)
        {
            upgradeModel.confirmation = SacrificeHelperMod.AutoSacrificeMode == AutoSacrificeMode.Off
                ? UpgradeType.TrueSunGod
                : "";
            var baseCost = Game.instance.model.GetUpgrade(upgradeModel.name).cost;
            upgradeModel.cost = CostHelper.CostForDifficulty(baseCost, InGame.instance) +
                                SacrificeHelperMod.AutoSacrificeMode switch
                                {
                                    AutoSacrificeMode.Off => 0,
                                    _ => 200_000
                                };
        }

        public static void ModifyGod(UpgradeModel upgradeModel)
        {
            upgradeModel.confirmation = "";
            var baseCost = Game.instance.model.GetUpgrade(upgradeModel.name).cost;
            var mod = SacrificeHelperMod.GodAlternateCostMod;
            upgradeModel.cost = CostHelper.CostForDifficulty((int) (baseCost * mod), InGame.instance);
        }

#endif

        public static Dictionary<string, Color> GetColors(Dictionary<string, float> worths, bool god)
        {
            var ret = new Dictionary<string, Color>();
            if (!god)
            {
                var worst = "";
                var min = float.MaxValue;
                foreach (var key in worths.Keys.Where(key => worths[key] < min))
                {
                    worst = key;
                    min = worths[key];
                }

                ret[worst] = Color.red;
            }


            foreach (var key in worths.Keys)
            {
                if (ret.ContainsKey(key))
                {
                    continue;
                }

                var worth = worths[key];
                var color = Color.red;
                if (worth > 50000)
                {
                    color = Color.green;
                }
                else if (key == "Magic")
                {
                    if (worth > 1000)
                    {
                        color = Color.white;
                    }
                }
                else if (worth > 300)
                {
                    color = Color.white;
                }

                ret[key] = color;
            }

            return ret;
        }

        public static bool IsValidTower(Tower tower) => !tower.towerModel.isPowerTower &&
                                                        !tower.towerModel.isGeraldoItem &&
                                                        !tower.towerModel.IsBeastHandlerPet &&
                                                        !tower.towerModel.isParagon &&
                                                        tower.towerModel.baseId != "TempleBase-TempleBase";

        public static Dictionary<string, float> GetTowerWorths(Tower tower) =>
            TowerSet.AllMonkeyTowerSets.Enumerate().ToDictionary(s => s.ToString(), s => GetTowerSetWorth(s, tower));

        private static float GetTowerSetWorth(TowerSet towerSet, Tower tower) => InGame.instance.GetTowerManager()
            .GetTowersInRange(tower.Position, tower.towerModel.range)
            .ToList()
            .Where(t => t.towerModel.towerSet == towerSet && t.Id != tower.Id && IsValidTower(t))
            .Sum(t => t.worth);

        private static ParagonTower FakeParagonTower(Tower tower) => new()
        {
            Sim = tower.Sim,
            entity = tower.entity,
            model = tower.model,
            tower = tower,
            isActive = true,
            activeAt = -1
        };

        public static UpgradeModel GetParagonUpgrade(Tower tower)
        {
            var gameModel = InGame.instance != null ? InGame.Bridge.Model : Game.instance.model;

            return tower.IsMutatedBy("HonoraryParagon") &&
                   ModHelper.HasMod("HonoraryParagons", out var honoraryParagons)
                ? honoraryParagons.Call<UpgradeModel>("GetParagonUpgrade", gameModel, tower.towerModel)
                : gameModel.GetParagonUpgradeForTowerId(tower.towerModel.baseId);
        }

        public static long GetParagonDegree(TowerToSimulation tower, out ParagonTower.InvestmentInfo investmentInfo,
            float bonus = 0)
        {
            var gameModel = tower.sim.Model;
            var degreeDataModel = gameModel.paragonDegreeDataModel;

            var paragonCost = tower.IsParagon
                ? GetParagonUpgrade(tower.tower).cost
                : tower.GetUpgradeCost(0, 6, -1, true);

            var powerFromMoneySpent = Mathf.Ceil(bonus * degreeDataModel.moneySpentOverX /
                                      ((1 + degreeDataModel.paidContributionPenalty) * paragonCost));
            var bonusInvestment = new ParagonTower.InvestmentInfo
            {
                powerFromMoneySpent = powerFromMoneySpent
            };

            if (tower.tower.entity.GetBehavior<ParagonTower>().Is(out var paragonTower))
            {
                investmentInfo = paragonTower.investmentInfo with
                {
                    totalInvestment = paragonTower.investmentInfo.totalInvestment + powerFromMoneySpent
                };
            }
            else
            {
                paragonTower = FakeParagonTower(tower.tower);
                paragonTower.upgradeCost = paragonCost;

                var index = 0;
                investmentInfo = InGame.instance.GetAllTowerToSim()
                    .Where(tts => !tts.IsParagon &&
                                  !tts.tower.IsMutatedBy("DoorGunnerMutator") &&
                                  (tts.Def.baseId == tower.Def.baseId ||
                                   tts.Def.GetChild<ParagonSacrificeBonusModel>() != null))
                    .OrderBy(tts => paragonTower.GetTowerInvestment(tts.tower).totalInvestment)
                    .Select(tts => paragonTower.GetTowerInvestment(tts.tower, tts.Def.tier >= 5 ? index++ : 3))
                    .Aggregate(bonusInvestment, (a, b) => ParagonTower.CombineInvestments(a, b, tower.tower.Sim));
            }


            var totalInvestment = investmentInfo.totalInvestment;

            if (ModHelper.HasMod("Paragonomics", out var paragonomics) &&
                (totalInvestment < 0 || totalInvestment > degreeDataModel.MaxInvestment))
            {
                return (int) paragonomics.Call("GetDegree", totalInvestment);
            }

            return ParagonTower.UpdateDegreeFromInvestment(totalInvestment, tower.tower.Sim, tower.tower);
        }
    }

    [HarmonyPatch(typeof(ParagonConfirmationPopup), nameof(ParagonConfirmationPopup.Init),
        typeof(int), typeof(int), typeof(int), typeof(TowerToSimulation), typeof(bool))]
    internal static class ParagonConfirmationPopup_Init
    {
        [HarmonyPrefix]
        private static void Prefix(TowerToSimulation? selectedTower, ref bool showDegreePrediction)
        {
            if (AlwaysShowParagonDegreePrediction && selectedTower != null)
            {
                showDegreePrediction = true;
            }
        }

        [HarmonyPostfix]
        private static void Postfix(ParagonConfirmationPopup __instance)
        {
            if (!UncappedParagonDegreePrediction || !__instance.showDegreePrediction) return;

            __instance.highestDegreeValue = int.MaxValue;
            __instance.UpdateCurrentInvestment(__instance.currentSlider.value);
        }
    }

    [HarmonyPatch(typeof(TowerToSimulation), nameof(TowerToSimulation.GetParagonDegreePrediction))]
    internal static class TowerToSimulation_GetParagonDegreePrediction
    {
        [HarmonyPrefix]
        private static bool Prefix(TowerToSimulation __instance, int upgradeCost, int investment, ref int __result)
        {
            if (!ModHelper.HasMod("Paragonomics")) return true;

            var paragonCost = Utils.GetParagonUpgrade(__instance.tower).cost;
            var subprime = !__instance.IsParagon && upgradeCost != 0 && InGame.Bridge.GetCash() < paragonCost;
            var bonus = subprime ? investment + upgradeCost - paragonCost : investment;
            __result = (int) Utils.GetParagonDegree(__instance, out _, bonus);
            return false;
        }
    }

    [HarmonyPatch(typeof(SunTempleConfirmationPopup), nameof(SunTempleConfirmationPopup.Init),
        typeof(Il2CppSystem.Action), typeof(Il2CppSystem.Action), typeof(PopupScreen.BackGround),
        typeof(Popup.TransitionAnim), typeof(bool), typeof(bool), typeof(TowerToSimulation))]
    internal static class SunTempleConfirmationPopup_Init
    {
        [HarmonyPrefix]
        private static void Prefix(ref bool showStats)
        {
            if (AlwaysShowTemplePrediction)
            {
                showStats = true;
            }
        }
    }

#if !USEFUL_UTILITIES
    [HarmonyPatch(typeof(SunTempleConfirmationPopup), nameof(SunTempleConfirmationPopup.UpdateSacrificeValues))]
    internal static class SunTempleConfirmationPopup_UpdateSacrificeValues
    {
        [HarmonyPostfix]
        private static void Postfix(SunTempleConfirmationPopup __instance)
        {
            if (!SacrificeHelperMod.FourCategorySunTemples || __instance.trueSunTemple) return;

            __instance.primaryAmountTxt.color = Color.white;
            __instance.militaryAmountTxt.color = Color.white;
            __instance.magicAmountTxt.color = Color.white;
            __instance.supportAmountTxt.color = Color.white;
        }
    }
#endif
}

internal static class TowerSetExt
{
    extension(TowerSet towerSet)
    {
        public IEnumerable<TowerSet> Enumerate()
        {
            var values = Enum.GetValues<TowerSet>();
            var i = 1;
            while (values.Contains((TowerSet) i))
            {
                if (towerSet.HasFlag((TowerSet) i))
                {
                    yield return (TowerSet) i;
                }

                i *= 2;
            }
        }
    }
}
