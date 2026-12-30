global using Ref = System.Object;
global using GameAction = System.Action;
global using JsonName = Newtonsoft.Json.JsonPropertyAttribute;

using System;
using System.Collections.Generic;
using System.Linq;
using BepInEx;
using BepInEx.Bootstrap;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.Trading;
using EFT.UI;
using HarmonyLib;
using Newtonsoft.Json;

namespace Flogger
{
    // SPT 4.1: game objects are plain .NET ones. The same calls as Interop.Spt5.cs, so the rest is written once.
    internal static class Interop
    {
        private static readonly JsonSerializerSettings Writing = new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore };

        // Private here. In a class of its own, so if a game update renames it only selling stops, not prices too.
        private static class Hidden
        {
            public static readonly AccessTools.FieldRef<ItemUiContext, ItemController> ItemControllerOf =
                AccessTools.FieldRefAccess<ItemUiContext, ItemController>("_itemController");
        }

        public static Dictionary<string, PluginInfo> Plugins => Chainloader.PluginInfos;

        public static IEnumerable<T> Items<T>(IEnumerable<T> source)
        {
            return source ?? new T[0];
        }

        public static bool Same(object a, object b)
        {
            return ReferenceEquals(a, b);
        }

        // Unity's own comparison, for which a destroyed object is null
        public static bool Same(UnityEngine.Object a, UnityEngine.Object b)
        {
            return a == b;
        }

        // what a game object is known by in a dictionary (neither Item nor Trader has an Equals of its own)
        public static Ref Key(object obj)
        {
            return obj;
        }

        public static string ClassName(object obj)
        {
            return obj?.GetType().FullName;
        }

        public static bool Is<T>(object obj) where T : class
        {
            return obj is T;
        }

        public static T TryCast<T>(this object obj) where T : class
        {
            return obj as T;
        }

        // A Unity object that still exists: a cached button may have been destroyed with its menu since.
        public static bool Alive(UnityEngine.Object obj)
        {
            return obj != null;
        }

        public static ItemController ControllerOf(ItemUiContext context)
        {
            return context != null ? Hidden.ItemControllerOf(context) : null;
        }

        // The place of a trader being visited. The hideout's is told by its type.
        public static bool IsMenuWorld(GameWorld world, TarkovApplication app)
        {
            return ReferenceEquals(world, app?.NarrateControllerAccess?._gameWorld);
        }

        // What the trader pays for the item now, in its own currency. Nothing if it doesn't buy it.
        public static bool Price(Trader trader, Item item, out int amount, out string currency)
        {
            amount = 0;
            currency = null;
            Trader.ItemPrice? offer;
            try
            {
                offer = trader.GetUserItemPrice(item);
            }
            catch (OverflowException)
            {
                return false;
            }

            // HasValue, not == null: that would go through MongoID's conversion from a string
            if (!offer.HasValue || !offer.Value.CurrencyId.HasValue || offer.Value.Amount <= 0)
                return false;
            amount = offer.Value.Amount;
            currency = offer.Value.CurrencyId.Value.ToString();
            return true;
        }

        public static TradingItemReference[] ForSale(List<Sale> sales)
        {
            return sales.Select(s => new TradingItemReference { Item = s.Item, Count = s.Count, SchemeId = 0 }).ToArray();
        }

        public static string[] Strings(string[] values)
        {
            return values;
        }

        public static BarterTemplate[] Requirements(BarterTemplate one)
        {
            return new[] { one };
        }

        public static GameAction Act(Action action)
        {
            return action;
        }

        public static Callback Answer(Action<IResult> action)
        {
            return new Callback(action);
        }

        public static T ReadJson<T>(string text)
        {
            return JsonConvert.DeserializeObject<T>(text);
        }

        public static string WriteJson<T>(T value)
        {
            return JsonConvert.SerializeObject(value, Writing);
        }
    }
}
