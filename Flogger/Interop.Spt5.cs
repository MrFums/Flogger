global using Ref = System.IntPtr;
global using GameAction = Il2CppSystem.Action;
global using JsonName = System.Text.Json.Serialization.JsonPropertyNameAttribute;

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Comfort.Common;
using EFT;
using EFT.InventoryLogic;
using EFT.Trading;
using EFT.UI;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;

namespace Flogger
{
    // SPT 5.0's game is IL2CPP: its objects come wrapped, and a new wrapper can be made for the same object at any time,
    // so objects are told apart by their pointer, never by reference. The same calls as Interop.Spt41.cs.
    internal static class Interop
    {
        private static readonly JsonSerializerOptions Reading = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        private static readonly JsonSerializerOptions Writing = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

        public static Dictionary<string, PluginInfo> Plugins => IL2CPPChainloader.Instance?.Plugins;

        public static IEnumerable<T> Items<T>(Il2CppSystem.Collections.Generic.IEnumerable<T> source) where T : Il2CppObjectBase
        {
            if (source == null)
                yield break;

            var enumerator = source.GetEnumerator();
            var plain = enumerator.Cast<Il2CppSystem.Collections.IEnumerator>();
            while (plain.MoveNext())
                yield return enumerator.Current;
        }

        public static bool Same(Il2CppObjectBase a, Il2CppObjectBase b)
        {
            if (a == null || b == null)
                return a == null && b == null;
            return a.Pointer == b.Pointer;
        }

        // what a game object is known by in a dictionary
        public static Ref Key(Il2CppObjectBase obj)
        {
            return obj == null ? IntPtr.Zero : obj.Pointer;
        }

        // The class the game itself has for an object. A patch gets the wrapper of the type the method declares, so
        // GetType() doesn't tell for a class another mod added.
        public static string ClassName(Il2CppObjectBase obj)
        {
            if (obj == null || obj.Pointer == IntPtr.Zero)
                return null;
            IntPtr type = IL2CPP.il2cpp_object_get_class(obj.Pointer);
            return Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_namespace(type)) + "." + Marshal.PtrToStringAnsi(IL2CPP.il2cpp_class_get_name(type));
        }

        public static bool Is<T>(Il2CppObjectBase obj) where T : Il2CppObjectBase
        {
            return obj != null && obj.TryCast<T>() != null;
        }

        // A Unity object that still exists: a cached button may have been destroyed with its menu since.
        public static bool Alive(UnityEngine.Object obj)
        {
            return obj != null && obj.Pointer != IntPtr.Zero && obj;
        }

        public static ItemController ControllerOf(ItemUiContext context)
        {
            return context?._itemController;
        }

        // The hideout or a trader's place, by the worlds the game's own controllers hold. With Fika installed those come
        // out as plain ClientLocalGameWorlds, so their type doesn't tell.
        public static bool IsMenuWorld(GameWorld world, TarkovApplication app)
        {
            return Same(world, app?.HideoutControllerAccess?._hideoutGameLoader?._hideoutGameWorld)
                   || world.Pointer == TraderWorld(app?.NarrateControllerAccess);
        }

        // Read by its pointer: the field says NarrateGameWorld, which isn't what it holds with Fika installed.
        private static IntPtr TraderWorld(TarkovApplication.NarrateController visits)
        {
            if (visits == null)
                return IntPtr.Zero;
            if (_traderWorldField == IntPtr.Zero)
                _traderWorldField = IL2CPP.GetIl2CppField(Il2CppClassPointerStore<TarkovApplication.NarrateController>.NativeClassPtr, "_gameWorld");
            return Marshal.ReadIntPtr(visits.Pointer + (int)IL2CPP.il2cpp_field_get_offset(_traderWorldField));
        }

        private static IntPtr _traderWorldField;

        // What the trader pays for the item now, in its own currency. Nothing if it doesn't buy it.
        public static bool Price(Trader trader, Item item, out int amount, out string currency)
        {
            amount = 0;
            currency = null;
            Il2CppSystem.Nullable<Trader.ItemPrice> offer;
            try
            {
                offer = trader.GetUserItemPrice(item);
            }
            catch (OverflowException)
            {
                return false;
            }

            if (offer == null || !offer.HasValue)
                return false;
            Trader.ItemPrice price = offer.Value;
            if (price.CurrencyId == null || !price.CurrencyId.HasValue || price.Amount <= 0)
                return false;
            amount = price.Amount;
            currency = price.CurrencyId.Value.ToString();
            return true;
        }

        public static Il2CppReferenceArray<TradingItemReference> ForSale(List<Sale> sales)
        {
            var references = new Il2CppReferenceArray<TradingItemReference>(sales.Count);
            for (int i = 0; i < sales.Count; i++)
                references[i] = new TradingItemReference(sales[i].Item, sales[i].Count, 0);
            return references;
        }

        public static Il2CppStringArray Strings(string[] values)
        {
            return new Il2CppStringArray(values);
        }

        public static Il2CppReferenceArray<BarterTemplate> Requirements(BarterTemplate one)
        {
            return new Il2CppReferenceArray<BarterTemplate>(new[] { one });
        }

        public static GameAction Act(Action action)
        {
            return (GameAction)action;
        }

        public static Callback Answer(Action<IResult> action)
        {
            return action;
        }

        public static T ReadJson<T>(string text)
        {
            return JsonSerializer.Deserialize<T>(text, Reading);
        }

        public static string WriteJson<T>(T value)
        {
            return JsonSerializer.Serialize(value, Writing);
        }
    }
}
