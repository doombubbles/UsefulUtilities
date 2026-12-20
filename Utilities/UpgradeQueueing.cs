using System;
using System.Collections.Generic;
using System.Linq;
using BTD_Mod_Helper;
using BTD_Mod_Helper.Api.Components;
using BTD_Mod_Helper.Api.Enums;
using BTD_Mod_Helper.Api.ModOptions;
using HarmonyLib;
using Il2CppAssets.Scripts;
using Il2CppAssets.Scripts.Models.Towers;
using Il2CppAssets.Scripts.Models.Towers.Upgrades;
using Il2CppAssets.Scripts.Simulation;
using Il2CppAssets.Scripts.Simulation.Towers;
using Il2CppAssets.Scripts.Unity.Bridge;
using Il2CppAssets.Scripts.Unity.UI_New.InGame;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.Stats;
using Il2CppAssets.Scripts.Unity.UI_New.InGame.TowerSelectionMenu;
using Il2CppInterop.Runtime.Attributes;
using Il2CppNinjaKiwi.Common;
using MelonLoader;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace UsefulUtilities.Utilities;

public class UpgradeQueueing : UsefulUtility
{
    public enum Mode
    {
        Off,
        Shift,
        Any
    }

    protected override int Order => -1;

    public static readonly ModSettingEnum<Mode> UpgradeQueueingMode = new(Mode.Shift)
    {
        description = "Allows you to queue upgrades to be automatically purchased later once you have the cash. " +
                      "Default mode is 'Shift', which means holding the Shift key while trying to upgrade a tower will queue the upgrade. " +
                      "The 'Any' mode makes any upgrade attempt queue the upgrade if you don't have the cash for it."
    };

    public static bool Off => UpgradeQueueingMode == Mode.Off;
    public static bool Shift => UpgradeQueueingMode == Mode.Shift;
    public static bool Any => UpgradeQueueingMode == Mode.Any;

    public record QueuedUpgrade(ObjectId TowerId, int Path, int Tier, string UpgradeId);
    public static readonly List<QueuedUpgrade> QueuedUpgrades = [];

    private static BloonsMod? PathsPlusPlus => field ??= ModHelper.GetMod(nameof(PathsPlusPlus));

    public static void EnqueueUpgrade(QueuedUpgrade queuedUpgrade)
    {
#if DEBUG
        ModHelper.Msg<UsefulUtilitiesMod>($"Queuing upgrade {queuedUpgrade.UpgradeId.Localize()}");
#endif
        QueuedUpgrades.Add(queuedUpgrade);
        OnQueueChanged();
    }

    public static void DequeueUpgrade(QueuedUpgrade queuedUpgrade)
    {
#if DEBUG
        ModHelper.Msg<UsefulUtilitiesMod>($"Canceling queued upgrade {queuedUpgrade.UpgradeId.Localize()}");
#endif

        QueuedUpgrades.Remove(queuedUpgrade);
        QueuedUpgrades.RemoveAll(upgrade =>
            upgrade.TowerId == queuedUpgrade.TowerId &&
            upgrade.Path == queuedUpgrade.Path &&
            upgrade.Tier > queuedUpgrade.Tier);
        OnQueueChanged();
    }

    public static void OnQueueChanged()
    {
        UpgradeQueue.Instance.Refresh(QueuedUpgrades);

        if (TowerSelectionMenu.instance.selectedTower != null)
        {
            foreach (var upgradeObject in TowerSelectionMenu.instance.upgradeButtons)
            {
                upgradeObject.UpdateVisuals(upgradeObject.path, false);
            }
        }
    }

    public static void PruneQueue()
    {
        var towerManager = Simulation.Current.towerManager;
        var removed = QueuedUpgrades.RemoveAll(upgrade =>
            towerManager.GetTowerById(upgrade.TowerId) is not { IsDestroyed: false } tower ||
            Tiers(tower)[upgrade.Path] >= upgrade.Tier);
        if (removed > 0)
        {
            OnQueueChanged();
        }
    }

    private static float delay;

    private static bool processingUpgrade;

    public override void OnUpdate()
    {
        if (Off || InGame.instance == null || InGame.Bridge == null) return;

        TryCreateBluePipSprite();

        if (delay > 0) delay -= Time.unscaledDeltaTime;

        // Make upgrade hotkeys work with queueing with Shift
        if ((Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift)) &&
            TowerSelectionMenu.instance?.selectedTower != null)
        {
            var hotkeys = InGame.instance.hotkeys;
            var pathHotkeys = new[]
                { hotkeys.upgradePath1Hotkey, hotkeys.upgradePath2Hotkey, hotkeys.upgradePath3Hotkey };
            for (var i = 0; i < pathHotkeys.Length; i++)
            {
                var hotkey = pathHotkeys[i];
                if (Input.GetKeyDown(hotkey.boundPath.GetKeyCode()))
                {
                    TowerSelectionMenu.instance.UpgradeTower(i);
                }
            }
        }

        var towerManager = Simulation.Current.towerManager;

        if (!QueuedUpgrades.Any())
        {
            processingUpgrade = false;
            return;
        }

        if (processingUpgrade) return;

        var queuedUpgrade = QueuedUpgrades.First();

        var tower = towerManager.GetTowerById(queuedUpgrade.TowerId);

        if (tower == null)
        {
            QueuedUpgrades.Remove(queuedUpgrade);
            OnQueueChanged();
            return;
        }

        var cost = 99999999f;

        if (towerManager.CanUpgradeTower(tower, queuedUpgrade.Path, queuedUpgrade.Tier, tower.PlayerOwnerId,
                ref cost))
        {
            processingUpgrade = true;
            UnityToSimulation.Current.UpgradeTower(UnityToSimulation.Current.GetInputId(), tower.Id,
                queuedUpgrade.Path, 0, new Action<bool>(success =>
            {
                if (success)
                {
                    QueuedUpgrades.Remove(queuedUpgrade);
                }
                processingUpgrade = false;
            }));
        }
    }

    private static UpgradePathModel? GetUpgrade(TowerModel towerModel, int path) => towerModel.upgrades
        .FirstOrDefault(u => UnityToSimulation.Current.Model.GetUpgrade(u.upgrade)?.path == path);

    private static List<int> Tiers(Tower tower) =>
        PathsPlusPlus?.Call("GetTiers", tower) as List<int> ?? tower.towerModel.tiers.ToList();

    [HarmonyPatch(typeof(TowerSelectionMenu), nameof(TowerSelectionMenu.UpgradeTower), typeof(int), typeof(bool))]
    internal static class TowerSelectionMenu_UpgradeTower
    {
        [HarmonyPrefix]
        internal static bool Prefix(TowerSelectionMenu __instance, int index, bool isParagon)
        {
            var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (isParagon || delay > 0 || Off || Shift && !shift) return true;

            var tower = __instance.selectedTower;

            var cost = tower.GetUpgradeCost(index, __instance.upgradeButtons[index]!.tier + 1, -1, isParagon);

            if (__instance.Bridge.GetCash() >= cost && !shift) return true;

            var queuedUpgradesForTower = QueuedUpgrades
                .Where(upgrade => upgrade.TowerId == tower.Id)
                .ToArray();

            var tiers = Tiers(tower.tower).ToArray();
            var gameModel = __instance.Bridge.Model;
            var towerModel = tower.Def;
            foreach (var queuedUpgrade in queuedUpgradesForTower)
            {
                tiers[queuedUpgrade.Path] = queuedUpgrade.Tier;

                if (queuedUpgrade is { Path: < 3, Tier: <= 5 })
                {
                    var u = GetUpgrade(towerModel, queuedUpgrade.Path);
                    if (u == null) return !shift;
                    towerModel = gameModel.GetTowerFromId(u.tower);
                }

                if (PathsPlusPlus != null)
                {
                    for (var path = 0; path < tiers.Length; path++)
                    {
                        if (!(bool) PathsPlusPlus.Call("ValidTiers", towerModel.baseId, path, tiers))
                        {
                            return !shift;
                        }
                    }
                }
            }
            var tier = ++tiers[index];

            string? upgrade = null;

            if (PathsPlusPlus != null)
            {
                for (var path = 0; path < tiers.Length; path++)
                {
                    if (!(bool) PathsPlusPlus.Call("ValidTiers", towerModel.baseId, path, tiers))
                    {
                        return !shift;
                    }
                }

                upgrade ??= PathsPlusPlus.Call("GetUpgrade", tower.tower, index, tier - 1) as string;
            }

            if (index < 3 && tier <= 5)
            {
                upgrade ??= GetUpgrade(towerModel, index)?.upgrade;
            }

            if (upgrade == null) return !shift;

            if (!__instance.Bridge.IsUpgradeLocked(tower.Id, index, tier) && InGame.instance.Player.HasUpgrade(upgrade))
            {
                EnqueueUpgrade(new QueuedUpgrade(tower.Id, index, tier, upgrade));
                delay = .1f;
            }

            return !shift;
        }
    }

    [HarmonyPatch(typeof(CashDisplay), nameof(CashDisplay.Initialise))]
    internal static class CashDisplay_Initialise
    {
        [HarmonyPrefix]
        internal static void Prefix(CashDisplay __instance)
        {
            if (Off) return;

            UpgradeQueue.Create(__instance.transform);
        }
    }

    [HarmonyPatch(typeof(CashDisplay), nameof(CashDisplay.OnCashChanged))]
    internal static class CashDisplay_OnCashChanged
    {
        [HarmonyPostfix]
        internal static void Postfix(CashDisplay __instance)
        {
            if (Off) return;

            var upgradeQueue = __instance.GetComponentInChildren<UpgradeQueue>();
            if (upgradeQueue == null) return;
            upgradeQueue.Refresh(QueuedUpgrades);
            // upgradeQueue.transform.localPosition = new Vector3(__instance.text.preferredWidth, 0, 0) + upgradeQueue.offset;
        }
    }

    [RegisterTypeInIl2Cpp(false)]
    internal class UpgradeQueue(IntPtr ptr) : MonoBehaviour(ptr)
    {
        public static UpgradeQueue Instance { get; private set; } = null!;
        public ModHelperScrollPanel scrollPanel = null!;
        // public Vector3 offset = new(-250, -10, 0);

        public readonly Il2CppSystem.Collections.Generic.List<QueuedUpgradeIcon> allIcons = new();

        [HideFromIl2Cpp]
        public void Refresh(IEnumerable<QueuedUpgrade> queuedUpgrades)
        {
            var upgrades = queuedUpgrades.ToArray();
            while (upgrades.Length >= allIcons.Count)
            {
                var newIcon = QueuedUpgradeIcon.Create(scrollPanel);
                allIcons.Add(newIcon);
            }

            for (var i = 0; i < upgrades.Length; i++)
            {
                var icon = allIcons[i];
                icon.gameObject.SetActive(true);
                icon.SetUpgrade(upgrades[i]);
            }
            for (var i = upgrades.Length; i < allIcons.Count; i++)
            {
                allIcons[i].gameObject.SetActive(false);
            }
        }

        public static UpgradeQueue Create(Transform parent)
        {
            var queue = parent.gameObject.AddModHelperScrollPanel(new Info("QueuedUpgrades")
            {
                Height = 100, Width = 550, Pivot = new Vector2(0, 0.5f), Anchor = new Vector2(0, 0.5f), Y = -125
            }, RectTransform.Axis.Horizontal, "", 25f);
            queue.ScrollContent.RectTransform.pivot = new Vector2(0, 0.5f);
            queue.Mask.showMaskGraphic = false;
            queue.Mask.graphic.raycastTarget = false;

            var upgradeQueue = queue.AddComponent<UpgradeQueue>();
            upgradeQueue.scrollPanel = queue;

            Instance = upgradeQueue;

            return upgradeQueue;
        }
    }

    [RegisterTypeInIl2Cpp(false)]
    internal class QueuedUpgradeIcon(IntPtr ptr) : MonoBehaviour(ptr)
    {
        public ModHelperButton button = null!;
        public QueuedUpgrade? upgrade;

        [HideFromIl2Cpp]
        public void SetUpgrade(QueuedUpgrade queuedUpgrade)
        {
            upgrade = queuedUpgrade;
            var upgradeModel = InGame.Bridge.Model.GetUpgrade(queuedUpgrade.UpgradeId);
            button.Image.LoadSprite(upgradeModel.icon);
        }

        public static QueuedUpgradeIcon Create(ModHelperScrollPanel parent)
        {
            var button = ModHelperButton.Create(new Info("QueuedUpgrade", 100), "", null);
            var queuedUpgradeIcon = button.AddComponent<QueuedUpgradeIcon>();
            queuedUpgradeIcon.button = button;

            button.Button.SetOnClick(() =>
            {
                if (queuedUpgradeIcon.upgrade != null)
                {
                    DequeueUpgrade(queuedUpgradeIcon.upgrade);
                }
            });

            parent.AddScrollContent(button);

            return queuedUpgradeIcon;
        }
    }

    [HarmonyPatch(typeof(UpgradeObject), nameof(UpgradeObject.UpdateVisuals))]
    internal static class UpgradeObject_UpdateVisuals
    {
        [HarmonyPostfix]
        internal static void Postfix(UpgradeObject __instance)
        {
            if (Off) return;

            for (var i = 0; i < __instance.tiers.Count; i++)
            {
                var tierObject = __instance.tiers[i]!;
                var tier = i + 1;

                var index = QueuedUpgrades.FindIndex(upgrade =>
                    upgrade.TowerId == __instance.tts.Id && upgrade.Path == __instance.path && upgrade.Tier == tier);

                if (tierObject.onImage != null)
                {
                    var pip = GetOrCreateBluePip(tierObject);
                    ApplyBluePipSprite(pip, tierObject.onImage.sprite);
                    pip.gameObject.SetActive(index > -1);
                }

                var text = tierObject.GetComponentInChildren<ModHelperText>(true);

                if (text is null)
                {
                    text = tierObject.gameObject.AddModHelperComponent(
                        ModHelperText.Create(new Info("Queue", InfoPreset.FillParent), ""));
                    text.EnableAutoSizing();
                }

                text.transform.SetAsLastSibling();
                text.SetText(index > -1 ? (index + 1).ToString() : "");

                var button = tierObject.gameObject.GetComponentOrAdd<Button>();
                if (index > -1)
                {
                    button.onClick.SetListener(() => DequeueUpgrade(QueuedUpgrades[index]));
                }
                else
                {
                    button.onClick.RemoveAllListeners();
                }
            }
        }
    }

    private static void SelectTower(QueuedUpgrade queuedUpgrade)
    {
        var tts = InGame.Bridge.GetAllTowers().ToIl2CppList().ToArray().FirstOrDefault(t => t.Id == queuedUpgrade.TowerId);
        if (tts == null || !tts.IsSelectable) return;

        InGame.instance.InputManager.SetSelected(tts);
    }

    [HarmonyPatch(typeof(Button), nameof(Button.OnPointerClick))]
    internal static class Button_OnPointerClick
    {
        [HarmonyPostfix]
        internal static void Postfix(Button __instance, PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Right) return;

            var icon = __instance.GetComponent<QueuedUpgradeIcon>();
            if (icon == null || icon.upgrade == null) return;

            SelectTower(icon.upgrade);
        }
    }

    private const string BluePipName = "QueuedPip";
    private const float BluePipHue = 0.58f;
    private static Sprite? bluePipSprite;
    private static bool bluePipFailed;
    private static readonly HashSet<int> fallbackPips = [];

    private static void TryCreateBluePipSprite()
    {
        if (bluePipSprite != null || bluePipFailed) return;

        var menu = TowerSelectionMenu.instance;
        if (menu == null || menu.upgradeButtons == null) return;

        foreach (var upgradeObject in menu.upgradeButtons)
        {
            if (upgradeObject == null || upgradeObject.tiers == null) continue;

            foreach (var tierObject in upgradeObject.tiers)
            {
                if (tierObject == null || tierObject.onImage == null || tierObject.onImage.sprite == null) continue;

                GetBluePipSprite(tierObject.onImage.sprite);

                if (menu.selectedTower != null)
                {
                    foreach (var u in menu.upgradeButtons)
                    {
                        u.UpdateVisuals(u.path, false);
                    }
                }

                return;
            }
        }
    }

    private static void ApplyBluePipSprite(Image pip, Sprite? green)
    {
        var blue = GetBluePipSprite(green);
        if (blue != null)
        {
            if (pip.sprite != blue) pip.sprite = blue;
            pip.enabled = true;
            return;
        }

        if (!bluePipFailed)
        {
            pip.enabled = false;
            return;
        }

        if (fallbackPips.Add(pip.GetInstanceID()))
        {
            pip.SetSprite(VanillaSprites.BlueBtnSquareSmall);
        }
    }

    private static Image GetOrCreateBluePip(TierObject tierObject)
    {
        var onImage = tierObject.onImage;
        var parent = onImage.transform == tierObject.transform ? tierObject.transform : onImage.transform.parent;

        var existing = parent.Find(BluePipName);
        if (existing != null) return existing.GetComponent<Image>();

        var pipObject = new GameObject(BluePipName);
        var rect = pipObject.AddComponent<RectTransform>();
        rect.SetParent(parent, false);

        if (parent == onImage.transform.parent)
        {
            var source = onImage.rectTransform;
            rect.anchorMin = source.anchorMin;
            rect.anchorMax = source.anchorMax;
            rect.pivot = source.pivot;
            rect.anchoredPosition = source.anchoredPosition;
            rect.sizeDelta = source.sizeDelta;
            rect.localScale = source.localScale;
            rect.localRotation = source.localRotation;
        }
        else
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        rect.SetAsLastSibling();

        var image = pipObject.AddComponent<Image>();
        image.type = onImage.type;
        image.preserveAspect = onImage.preserveAspect;
        image.pixelsPerUnitMultiplier = onImage.pixelsPerUnitMultiplier;
        image.raycastTarget = false;

        return image;
    }

    private static Sprite? GetBluePipSprite(Sprite? green)
    {
        if (bluePipSprite != null) return bluePipSprite;
        if (green == null || bluePipFailed) return null;

        RenderTexture? renderTexture = null;
        var previous = RenderTexture.active;
        try
        {
            if (green.packed && green.packingRotation != SpritePackingRotation.None)
            {
                bluePipFailed = true;
                return null;
            }

            var source = green.texture;
            var area = green.textureRect;
            var width = Mathf.RoundToInt(area.width);
            var height = Mathf.RoundToInt(area.height);

            renderTexture = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32);
            Graphics.Blit(source, renderTexture);
            RenderTexture.active = renderTexture;

            var copy = new Texture2D(width, height, TextureFormat.RGBA32, false);
            copy.ReadPixels(new Rect(area.x, area.y, width, height), 0, 0);
            copy.Apply();

            var pixels = copy.GetPixels();

            float hueSum = 0;
            var hueCount = 0;
            for (var i = 0; i < pixels.Length; i++)
            {
                var c = pixels[i];
                Color.RGBToHSV(c, out var h, out var s, out _);
                if (c.a > 0.5f && s > 0.3f)
                {
                    hueSum += h;
                    hueCount++;
                }
            }

            var shift = BluePipHue - (hueCount > 0 ? hueSum / hueCount : 0.33f);

            for (var i = 0; i < pixels.Length; i++)
            {
                var c = pixels[i];
                Color.RGBToHSV(c, out var h, out var s, out var v);
                h = ((h + shift) % 1 + 1) % 1;
                var blue = Color.HSVToRGB(h, s, v);
                blue.a = c.a;
                pixels[i] = blue;
            }

            copy.SetPixels(pixels);
            copy.Apply();

            var pivot = new Vector2(green.pivot.x / green.rect.width, green.pivot.y / green.rect.height);
            bluePipSprite = Sprite.Create(copy, new Rect(0, 0, width, height), pivot, green.pixelsPerUnit, 0,
                SpriteMeshType.FullRect, green.border);

            copy.hideFlags = HideFlags.DontUnloadUnusedAsset;
            bluePipSprite.hideFlags = HideFlags.DontUnloadUnusedAsset;

            return bluePipSprite;
        }
        catch (Exception e)
        {
            bluePipFailed = true;
            ModHelper.Warning<UsefulUtilitiesMod>($"Couldn't make the blue queued pip, using a fallback: {e.Message}");
            return null;
        }
        finally
        {
            RenderTexture.active = previous;
            if (renderTexture != null) RenderTexture.ReleaseTemporary(renderTexture);
        }
    }

    [HarmonyPatch(typeof(Tower), nameof(Tower.OnDestroy))]
    internal static class Tower_OnDestroy
    {
        [HarmonyPostfix]
        internal static void Postfix()
        {
            PruneQueue();
        }
    }

    [HarmonyPatch(typeof(Tower), nameof(Tower.OnUpgrade))]
    internal static class Tower_OnUpgrade
    {
        [HarmonyPostfix]
        internal static void Postfix(Tower __instance)
        {
            PruneQueue();
        }
    }
}
