using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using EFT.Communications;
using EFT.InventoryLogic;
using EFT.UI;
using EFT.UI.DragAndDrop;
using EFT.UI.Ragfair;
using HarmonyLib;
using UnityEngine;
using UnityEngine.EventSystems;
#if SPT5
using BepInEx.Unity.IL2CPP;
using BepInEx.Unity.IL2CPP.Configuration;
using Il2CppInterop.Runtime.Injection;
#endif

namespace Flogger
{
    public enum SellTo
    {
        WhoeverPaysMost,
        TradersOnly,
        FleaOnly
    }

    // What the player wants to be paid in
    public enum PayIn
    {
        Roubles,
        Dollars,
        Euros
    }

    public enum FleaRefused
    {
        Ask,
        SellToTrader,
        KeepIt
    }

    public enum MenuSpot
    {
        UnderInspect,
        UnderWishlist,
        Bottom
    }

    public enum SellSpeed
    {
        NearInstant,
        Fast,
        Normal,
        MaxProfit,
        Custom
    }

    // Read by Configuration Manager by name.
    internal sealed class ConfigurationManagerAttributes
    {
        public bool? Browsable;
        public int? Order;
    }

#if SPT5
    // BasePlugin has no Update on SPT 5.0, so this injected component runs the per-frame work.
    internal class Runner : MonoBehaviour
    {
        public Runner(IntPtr pointer) : base(pointer)
        {
        }

        private void Update()
        {
            Plugin.Tick();
        }
    }

    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency("com.sptushonka.core", BepInDependency.DependencyFlags.HardDependency)]
    public class Plugin : BasePlugin
#else
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency("com.SPT.core", BepInDependency.DependencyFlags.HardDependency)]
    public class Plugin : BaseUnityPlugin
#endif
    {
        public const string Guid = "com.fums.flogger";
        public const string Name = "Fums-Flogger";
        // the same number as in Flogger.csproj, one for both SPT versions
        public const string Version = "1.2.3";

#if SPT5
        internal static new ManualLogSource Log;
#else
        internal static ManualLogSource Log;
#endif

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<SellTo> Where;
        internal static ConfigEntry<PayIn> PaidIn;
        internal static ConfigEntry<bool> OnlyPaidIn;
        internal static ConfigEntry<int> FleaMargin;
        internal static ConfigEntry<int> ListingShare;
        internal static ConfigEntry<SellSpeed> Speed;
        internal static ConfigEntry<FleaRefused> IfFleaRefuses;
        internal static ConfigEntry<bool> IncludeFence;
        internal static ConfigEntry<bool> PriceInMenu;
        internal static ConfigEntry<bool> InMenu;
        internal static ConfigEntry<MenuSpot> MenuPosition;
        internal static ConfigEntry<KeyboardShortcut> SellKey;

        private static readonly ConfigurationManagerAttributes SpeedShown = Shown(80, false);
        private static readonly ConfigurationManagerAttributes ShareShown = Shown(70);
        private static readonly ConfigurationManagerAttributes MarginShown = Shown(60);
        private static MethodInfo _rebuild;
        private static object _configManager;
        private static bool _patched;

        // Better Flea's client: its current GUID, and the one older versions had.
        internal static bool BetterFlea => FleaValue.HasBetterFlea || HasPlugin("com.fums.betterflea") || HasPlugin("com.fums.betterflea.client");

        private static bool HasPlugin(string guid)
        {
            return Interop.Plugins != null && Interop.Plugins.ContainsKey(guid);
        }

        internal static int ListingPercent
        {
            get
            {
                if (!BetterFlea)
                    return ListingShare.Value;
                switch (Speed.Value)
                {
                    case SellSpeed.NearInstant:
                        return 85;
                    case SellSpeed.Fast:
                        return 90;
                    case SellSpeed.Normal:
                        return 100;
                    case SellSpeed.MaxProfit:
                        return 110;
                    default:
                        return ListingShare.Value;
                }
            }
        }

        // Better Flea sells a listing at 85% or less within seconds, so there's no wait to make up for.
        internal static int MarginPercent => BetterFlea && ListingPercent <= 85 ? 0 : FleaMargin.Value;

        private static ConfigurationManagerAttributes Shown(int order, bool browsable = true)
        {
            return new ConfigurationManagerAttributes { Order = order, Browsable = browsable };
        }

        // Only show the settings that do something: the slider on Custom (or without Better Flea), the margin when
        // it's used. Configuration Manager is told to redraw when that changes.
        internal static void ShowSettings()
        {
            bool betterFlea = BetterFlea;
            bool share = !betterFlea || Speed.Value == SellSpeed.Custom;
            bool margin = !betterFlea || ListingPercent > 85;
            if (SpeedShown.Browsable == betterFlea && ShareShown.Browsable == share && MarginShown.Browsable == margin)
                return;

            SpeedShown.Browsable = betterFlea;
            ShareShown.Browsable = share;
            MarginShown.Browsable = margin;
            try
            {
                if (_configManager == null && Interop.Plugins != null
                    && Interop.Plugins.TryGetValue("com.bepis.bepinex.configurationmanager", out PluginInfo info) && info.Instance != null)
                {
                    _configManager = info.Instance;
                    _rebuild = AccessTools.Method(info.Instance.GetType(), "BuildSettingList");
                }
                _rebuild?.Invoke(_configManager, null);
            }
            catch (Exception e)
            {
                Log.LogWarning($"Couldn't refresh the settings window: {e.Message}");
            }
        }

#if SPT5
        public override void Load()
        {
            Log = base.Log;
#else
        private void Awake()
        {
            Log = Logger;
#endif

            Enabled = Config.Bind("1. General", "Enabled", true,
                new ConfigDescription("Turn Quick sell on or off, both the menu entry and the key.",
                    null, Shown(100)));
            Where = Config.Bind("1. General", "Sell to", SellTo.WhoeverPaysMost,
                new ConfigDescription("WhoeverPaysMost: the flea or the best trader, whichever gives more money. "
                    + "TradersOnly / FleaOnly: never use the other one.",
                    null, Shown(90)));
            PaidIn = Config.Bind("1. General", "Currency", PayIn.Roubles,
                new ConfigDescription("What flea listings ask for: roubles, dollars or euros. The price is worked out "
                    + "in roubles, then turned into dollars or euros at the game's own exchange rate, the one the flea "
                    + "values money at. Something worth less than one dollar or euro can't be listed in it. "
                    + "Traders pay in their own currency unless 'Only traders who pay in this currency' is on.",
                    null, Shown(85)));
            Speed = Config.Bind("1. General", "Sell speed (Better Flea)", SellSpeed.NearInstant,
                new ConfigDescription("How fast Better Flea sells a Quick sell listing, and so what it asks. "
                    + "NearInstant: 85% of the flea value, sells in seconds. Fast: 90%, within about a minute. "
                    + "Normal: 100%, a few minutes. MaxProfit: 110%, can take hours and may not sell. "
                    + "Custom: set the listing price yourself. Only shown when Better Flea is installed.",
                    null, SpeedShown));
            ListingShare = Config.Bind("1. General", "Flea listing price (% of flea value)", 85,
                new ConfigDescription("Flea items are listed at this share of what they're worth on the flea "
                    + "in their current condition: Better Flea's own price when it's installed, otherwise the "
                    + "average flea price adjusted for condition. With Better Flea, 85% or less sells fastest, "
                    + "up to 100% sells slower, above it rarely sells and above 115% never does. "
                    + "With Better Flea this is only shown when Sell speed is Custom.",
                    new AcceptableValueRange<int>(30, 115), ShareShown));
            FleaMargin = Config.Bind("1. General", "Flea must pay this much more (%)", 10,
                new ConfigDescription("The flea only wins if, after its fee, it pays at least this much more "
                    + "than the best trader. Flea money comes later by mail and depends on the item selling, "
                    + "a trader pays on the spot. Hidden and not used with Better Flea when the listing price is "
                    + "85% or less, since those listings sell within seconds.",
                    new AcceptableValueRange<int>(0, 200), MarginShown));
            IfFleaRefuses = Config.Bind("1. General", "If the flea cannot take an item", FleaRefused.Ask,
                new ConfigDescription("When the flea would pay the most for an item but can't take it (banned, not found in raid, "
                    + "bought from a trader, no free offer slots, not enough roubles for the fee, or the listing is "
                    + "turned down). Ask: show why and ask before selling it to the best trader. "
                    + "SellToTrader: sell it to the best trader without asking. KeepIt: keep it.",
                    null, Shown(50)));
            OnlyPaidIn = Config.Bind("1. General", "Only traders who pay in this currency", false,
                new ConfigDescription("Skip traders who would pay in a different currency from the one set in "
                    + "Currency: for example Peacekeeper, who pays in dollars, or a modded trader who pays in dollars "
                    + "or euros. Off: any trader can buy, whatever they pay in.",
                    null, Shown(45)));
            IncludeFence = Config.Bind("1. General", "Include Fence", true,
                new ConfigDescription("Let Fence buy things when he pays the most.", null, Shown(40)));
            SellKey = Config.Bind("1. General", "Quick sell key", new KeyboardShortcut(KeyCode.Space),
                new ConfigDescription("Hold this and left click an item to sell it to the best trader, or right click "
                    + "to list it on the flea. If the flea can't take it, it's handled the way 'If the flea cannot "
                    + "take an item' says.",
                    null, Shown(30)));
            InMenu = Config.Bind("1. General", "Show Quick sell in the item menu", true,
                new ConfigDescription("Add Quick sell to the right click menu. The Quick sell key works either way.",
                    null, Shown(20)));
            MenuPosition = Config.Bind("1. General", "Quick sell position in the item menu", MenuSpot.UnderInspect,
                new ConfigDescription("Where Quick sell goes in the right click menu. UnderInspect: right below Inspect. "
                    + "UnderWishlist: right below Add to wishlist, above the pin and lock row. Bottom: last entry, "
                    + "after other mods' entries too, away from Open, so a click meant for Open can't sell a whole box.",
                    null, Shown(15)));
            PriceInMenu = Config.Bind("1. General", "Show where it goes in the menu", true,
                new ConfigDescription("Show the buyer and price next to Quick sell.", null, Shown(10)));

            var harmony = new Harmony(Guid);
            try
            {
#if SPT5
                ClassInjector.RegisterTypeInIl2Cpp<Runner>();
#endif
                Menu.Apply(harmony);
            }
            catch (Exception e)
            {
                harmony.UnpatchSelf();
                Log.LogError($"{Name} {Version} could not patch the item menu, Quick sell is off: {e}");
                return;
            }

            _patched = true;
            ShowSettings();
#if SPT5
            AddComponent<Runner>();
#endif
            Log.LogInfo($"{Name} {Version} loaded.");
        }

#if SPT5
        internal static void Tick()
        {
            MainThread.Pump();
#else
        private void Update()
        {
#endif
            if (_patched)
                Menu.Update();
        }
    }

    // UI Fixes' multi-select, looked up by name so UI Fixes isn't needed to load.
    internal static class Selection
    {
        private static bool _looked;
        private static MethodInfo _getCount;
        private static MethodInfo _getItems;

        public static List<Item> For(Item clicked)
        {
            var single = new List<Item> { clicked };
            if (!Find())
                return single;

            try
            {
                if ((int)_getCount.Invoke(null, null) < 2)
                    return single;

                var selected = ((IEnumerable<Item>)_getItems.Invoke(null, null)).ToList();
                return selected.Any(s => Interop.Same(s, clicked)) ? selected : single;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't read the UI Fixes selection, selling just the one item: {e.Message}");
                return single;
            }
        }

        private static bool Find()
        {
            if (!_looked)
            {
                _looked = true;
#if SPT5
                // Not AccessTools.TypeByName: on SPT 5.0 it scans every assembly and fills the log with warnings.
                Type controller = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => a.GetType("UIFixes.MultiSelectController", false))
                    .FirstOrDefault(t => t != null);
#else
                Type controller = AccessTools.TypeByName("UIFixes.MultiSelectController");
#endif
                if (controller != null)
                {
                    _getCount = AccessTools.Method(controller, "GetCount");
                    _getItems = AccessTools.Method(controller, "GetItems");
                }
                if (_getCount != null && _getItems != null)
                    Plugin.Log.LogDebug("UI Fixes found, Quick sell works on multi-select.");
            }
            return _getCount != null && _getItems != null;
        }
    }

    internal static class Menu
    {
        private const string EntryId = "flogger.quicksell";

        private static readonly HashSet<string> Explained = new HashSet<string>();
        private static Transform _inspect;
        private static Transform _wishlist;
        private static Transform _entry;
        private static Item _hovered;
        private static float _nextUpdate;

        private static Sprite Icon => EFTHardSettings.Instance?.StaticIcons?.GetBigCurrencySign(Currency.RoubleId);

        // Each method is looked up exactly and refused if it's missing, so a game update can't patch the wrong one.
        private static MethodInfo Find(Type type, string name, Type[] args)
        {
            MethodInfo method = args == null
                ? type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                : type.GetMethod(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly, null, args, null);
            return method ?? throw new MissingMethodException(type.FullName, name);
        }

        public static void Apply(Harmony harmony)
        {
            // SPT 5.0's game builds the menu from the item context alone, 4.1's also takes a close action.
#if SPT5
            var target = Find(typeof(ItemUiContext), nameof(ItemUiContext.GetItemContextInteractions), new[] { typeof(ItemContext) });
#else
            var target = Find(typeof(ItemUiContext), nameof(ItemUiContext.GetItemContextInteractions), new[] { typeof(ItemContext), typeof(Action) });
#endif
            harmony.Patch(target, postfix: new HarmonyMethod(typeof(Menu), nameof(Postfix)));

            try
            {
                var button = Find(typeof(InteractionButtonsContainer), nameof(InteractionButtonsContainer.CreateContextButton),
                    new[]
                    {
                        typeof(string), typeof(string), typeof(SimpleContextMenuButton), typeof(RectTransform), typeof(Sprite),
                        typeof(GameAction), typeof(GameAction), typeof(bool), typeof(bool)
                    });
                var dynamic = Find(typeof(InteractionButtonsContainer), nameof(InteractionButtonsContainer.CreateDynamicContextButton),
                    new[] { typeof(DynamicContextInteraction) });
                harmony.Patch(button, postfix: new HarmonyMethod(typeof(Menu), nameof(ButtonPostfix)));
                harmony.Patch(dynamic, postfix: new HarmonyMethod(typeof(Menu), nameof(DynamicPostfix)));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't move Quick sell to the top of the menu, it stays at the bottom: {e.Message}");
            }

            try
            {
                harmony.Patch(Find(typeof(ItemView), nameof(ItemView.OnPointerEnter), new[] { typeof(PointerEventData) }),
                    postfix: new HarmonyMethod(typeof(Menu), nameof(HoverPostfix)));
#if SPT5
                // Stash items are GridItemViews, which have their own OnPointerEnter; on SPT 5.0 the base one may never
                // run under it, so both are hooked (a repeat hover of the same item is skipped).
                harmony.Patch(Find(typeof(GridItemView), nameof(GridItemView.OnPointerEnter), new[] { typeof(PointerEventData) }),
                    postfix: new HarmonyMethod(typeof(Menu), nameof(HoverPostfix)));
#endif
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't ask for prices on hover: {e.Message}");
            }

            try
            {
#if SPT5
                // On SPT 5.0 a patch on ItemView's IPointerClickHandler.OnPointerClick never runs: the interop's
                // wrapper only names the interface's method, so the patch lands there and not on ItemView's own code.
                // The click goes on to OnClick, which stash items (GridItemView) override and gear slots inherit.
                var args = new[] { typeof(PointerEventData.InputButton), typeof(Vector2), typeof(bool) };
                harmony.Patch(Find(typeof(ItemView), nameof(ItemView.OnClick), args), prefix: new HarmonyMethod(typeof(Menu), nameof(ClickPrefix)));
                harmony.Patch(Find(typeof(GridItemView), nameof(GridItemView.OnClick), args), prefix: new HarmonyMethod(typeof(Menu), nameof(ClickPrefix)));
#else
                MethodInfo click = typeof(ItemView).GetInterfaceMap(typeof(IPointerClickHandler)).TargetMethods[0];
                harmony.Patch(click, prefix: new HarmonyMethod(typeof(Menu), nameof(ClickPrefix)));
#endif
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't hook item clicks, the Quick sell key is off: {e.Message}");
            }
        }

#if SPT5
        private static bool ClickPrefix(ItemView __instance, PointerEventData.InputButton button)
        {
            return Click(__instance, button);
        }
#else
        private static bool ClickPrefix(ItemView __instance, PointerEventData eventData)
        {
            return Click(__instance, eventData.button);
        }
#endif

        // Key + left click sells to a trader, key + right click lists on the flea. False: the game doesn't get the click.
        // On SPT 5.0 an exception escaping a prefix stops the game's own click, so nothing here may throw.
        private static bool Click(ItemView view, PointerEventData.InputButton button)
        {
            bool left;
            Item item;
            try
            {
                if (view == null)
                    return true;
                left = button == PointerEventData.InputButton.Left;
                if (!left && button != PointerEventData.InputButton.Right)
                    return true;
                if (!Plugin.Enabled.Value || Market.InRaid || !Keys.IsPressed(Plugin.SellKey.Value))
                    return true;

                item = view.Item;
                if (item == null || view.ItemContext == null || view.ItemContext.ViewType != EItemViewType.Inventory)
                    return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't read the click: {e.Message}");
                return true;
            }

            try
            {
                string why = QuickSeller.Unsellable(item, QuickSeller.PlayerStash, QuickSeller.PlayerController, true);
                if (why != null)
                    QuickSeller.Warn($"Can't Quick sell {QuickSeller.Name(item)}: {why}");
                else
                    QuickSeller.Sell(Selection.For(item), left ? SellTo.TradersOnly : SellTo.WhoeverPaysMost, !left);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Quick sell key failed: {e}");
            }
            return false;
        }

#if SPT5
        private static void Postfix(ItemUiContext __instance, ItemContext itemContext, ContextInteractions<EItemInfoButton> __result)
        {
            AddEntry(__instance, itemContext, null, __result);
        }
#else
        private static void Postfix(ItemUiContext __instance, ItemContext itemContext, Action closeAction,
            ContextInteractions<EItemInfoButton> __result)
        {
            AddEntry(__instance, itemContext, closeAction, __result);
        }
#endif

        // close: how to close the menu, when the game said
        private static void AddEntry(ItemUiContext context, ItemContext itemContext, Action close, ContextInteractions<EItemInfoButton> menu)
        {
            try
            {
                Item item = itemContext?.Item;
                if (!Plugin.Enabled.Value || !Plugin.InMenu.Value || menu == null || item == null || Market.InRaid)
                    return;
                // UI Fixes' menu for an empty slot: its item is what the slot is on, a whole gun or everything you wear
                if (Interop.ClassName(menu) == "UIFixes.EmptySlotMenu")
                    return;
                if (itemContext.ViewType != EItemViewType.Inventory)
                {
                    Hidden(item, $"not offered in the {itemContext.ViewType} view");
                    return;
                }

                string why = QuickSeller.Unsellable(item, QuickSeller.PlayerStash, QuickSeller.PlayerController, true);
                if (why != null)
                {
                    Hidden(item, why);
                    return;
                }

                var dynamic = menu._dynamicInteractions;
                if (dynamic != null)
                {
                    var stale = new List<string>();
                    foreach (var pair in dynamic)
                    {
                        if (pair.Value != null && pair.Value.Id == EntryId)
                            stale.Add(pair.Key);
                    }
                    foreach (string key in stale)
                        menu.RemoveDynamicInteraction(key);
                }

                GameAction sell = Interop.Act(() =>
                {
                    var items = Selection.For(item);
                    try
                    {
                        if (close != null)
                            close();
                        else
                            context.ContextMenu?.Close();
                    }
                    catch (Exception e)
                    {
                        Plugin.Log.LogWarning($"Couldn't close the menu: {e.Message}");
                    }
                    QuickSeller.Sell(items, Plugin.Where.Value);
                });
#if SPT5
                menu.AddDynamicInteraction(EntryId, Caption(item), sell, Icon, null, null);
#else
                menu.method_2(EntryId, Caption(item), sell, Icon);
#endif
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Couldn't add Quick sell to the menu: {e}");
            }
        }

        private static void Hidden(Item item, string why)
        {
            if (Explained.Add(item.StringTemplateId + why.Split('(')[0]))
                Plugin.Log.LogDebug($"No Quick sell for {QuickSeller.Name(item)}: {why}");
        }

        private static void ButtonPostfix(string key, SimpleContextMenuButton __result)
        {
            try
            {
                if (__result == null)
                    return;
                if (key == nameof(EItemInfoButton.Inspect) || key == nameof(EItemInfoButton.Examine))
                {
                    _inspect = __result.Transform;
                }
                else if (key == nameof(EItemInfoButton.AddToWishlist) || key == nameof(EItemInfoButton.RemoveFromWishlist))
                {
                    _wishlist = __result.Transform;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't read a menu button: {e.Message}");
            }
        }

        // Dynamic entries are added last; move Quick sell under Inspect or Wishlist per the setting. For Bottom it
        // moves again after each later dynamic entry (Fika's Send), so it ends up last. The inspect window's fixed-width
        // button grid has no room for the price, so it's left out there.
        private static void DynamicPostfix(InteractionButtonsContainer __instance, DynamicContextInteraction interaction)
        {
            try
            {
                RectTransform container = __instance._buttonsContainer;
                if (!Interop.Alive(container) || container.childCount == 0)
                    return;

                if (interaction == null || interaction.Id != EntryId)
                {
                    if (Plugin.MenuPosition.Value == MenuSpot.Bottom && In(_entry, container))
                        _entry.SetAsLastSibling();
                    return;
                }

                Transform entry = container.GetChild(container.childCount - 1);
                _entry = entry;
                if (Interop.Alive(__instance.GetComponentInParent<ItemSpecificationPanel>()))
                {
                    entry.gameObject.SetActive(false);
                    return;
                }

                Sprite icon = interaction.Icon;
                foreach (UnityEngine.UI.Image image in entry.GetComponentsInChildren<UnityEngine.UI.Image>())
                {
                    if (icon != null && image.sprite != null && Interop.Same(image.sprite, icon))
                        image.preserveAspect = true;
                }

                switch (Plugin.MenuPosition.Value)
                {
                    case MenuSpot.UnderInspect:
                        if (In(_inspect, container) && !Interop.Same(entry, _inspect))
                            entry.SetSiblingIndex(_inspect.GetSiblingIndex() + 1);
                        break;
                    case MenuSpot.UnderWishlist:
                        if (In(_wishlist, container) && !Interop.Same(entry, _wishlist))
                            entry.SetSiblingIndex(_wishlist.GetSiblingIndex() + 1);
                        break;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't place Quick sell in the menu: {e.Message}");
            }
        }

        private static bool In(Transform child, Transform container)
        {
            return Interop.Alive(child) && Interop.Same(child.parent, container);
        }

        private static void HoverPostfix(ItemView __instance)
        {
            Item item = __instance?.Item;
            if (item == null || Interop.Same(item, _hovered) || !Plugin.Enabled.Value || !Plugin.PriceInMenu.Value
                || Plugin.Where.Value == SellTo.TradersOnly || Market.InRaid)
                return;

            _hovered = item;
            try
            {
                if (!Market.NobodyBuys(item))
                    FleaValue.TryGet(item, out _);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't ask for a price on hover: {e.Message}");
            }
        }

        public static void Update()
        {
            if (Time.realtimeSinceStartup < _nextUpdate)
                return;
            _nextUpdate = Time.realtimeSinceStartup + 1f;
            Plugin.ShowSettings();

            // Trader prices are loaded whether or not the menu shows them, so a sale doesn't wait for them. After a
            // raid the game's new traders have none, and they're asked for here.
            if (Market.InRaid || !Plugin.Enabled.Value || Market.Session?.Profile == null)
                return;

            try
            {
                _ = Market.LoadTraderPrices();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't ask for prices ahead of the menu: {e.Message}");
            }
        }

        private static string Caption(Item item)
        {
            ItemController controller = QuickSeller.PlayerController;
            Stash stash = QuickSeller.PlayerStash;
            List<Item> picked = Selection.For(item);
            List<Item> items = QuickSeller.WithContents(picked.Count == 1 ? picked : QuickSeller.Sellable(picked, stash, controller, null));
            string plain = items.Count > 1 ? $"Quick sell ({items.Count} items)" : "Quick sell";
            if (!Plugin.PriceInMenu.Value)
                return plain;

            try
            {
                _ = Market.LoadTraderPrices();
                bool ready = Market.TraderPricesLoaded;
                RagFair ragFair = Market.OpenFlea;
                bool flea = Plugin.Where.Value != SellTo.TradersOnly;

                var sales = new List<Sale>();
                foreach (Item each in items)
                {
                    double value = 0d;
                    if (flea && !Market.NobodyBuys(each) && !FleaValue.TryGet(each, out value))
                        ready = false;
                    else if (ready)
                        sales.Add(Sale.For(each, value, ragFair, controller, Plugin.Where.Value));
                }
                if (!ready)
                    return plain;

                QuickSeller.Plan(sales, Market.FreeOffers(ragFair), sales.Any(s => s.FleaPossible) ? QuickSeller.Roubles(stash) : 0d,
                    Plugin.Where.Value);

                double total = 0d;
                double lost = 0d;
                Sale last = null;
                foreach (Sale sale in sales)
                {
                    if (sale.ToFlea)
                        total += sale.FleaNet;
                    else if (sale.HasTrader)
                        total += sale.Trader.Roubles;
                    if (sale.FleaLocked)
                        lost += sale.FleaNet - sale.Trader.Roubles;
                    last = sale;
                }

                if (items.Count > 1)
                {
                    if (total <= 0d)
                        return plain;
                    return lost >= 1d
                        ? $"Quick sell ({items.Count} items, ~{QuickSeller.Money(total)}, ~{QuickSeller.Money(lost)} lost to flea locks)"
                        : $"Quick sell ({items.Count} items, ~{QuickSeller.Money(total)})";
                }

                if (last == null)
                    return plain;
                string locked = last.FleaLocked ? $", flea locked ~{QuickSeller.FleaMoney(last.FleaNet)}" : "";
                if (total <= 0d)
                    return !last.HasTrader && !last.FleaPossible ? $"Quick sell (can't be sold{locked})" : plain;
                return last.ToFlea
                    ? $"Quick sell (flea ~{QuickSeller.FleaMoney(total)})"
                    : $"Quick sell ({last.Trader.Trader.LocalizedName} {QuickSeller.Money(last.Trader)}{locked})";
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't price {item.StringTemplateId} for the menu: {e.Message}");
                return plain;
            }
        }
    }
}
