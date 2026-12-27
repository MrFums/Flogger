using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Threading;
using System;
using Comfort.Common;
using EFT.InventoryLogic;
using EFT.Trading;
using EFT.UI.Ragfair;
using EFT;
using UnityEngine;

namespace Flogger
{
    internal static class Currency
    {
        public const string Rouble = "5449016a4bdc2d6f028b456f";
        public const string Dollar = "5696686a4bdc2da3298b456a";
        public const string Euro = "569668774bdc2da2298b4568";

        public static MongoID RoubleId => new MongoID(Rouble);
    }

    internal struct TraderBid
    {
        public Trader Trader;
        public double Roubles;

        // what the trader pays, in its own currency
        public int Amount;
        public string Currency;
    }

    internal static class Market
    {
        private const string FenceId = "579dc571d53a0658a154fbec";
        private const float RetryAfter = 10f;
        private const float MaxRetryAfter = 300f;

        // Keyed by the trader object, not its Id: after a raid the game makes new traders with the same Ids
        // and no price lists, and those must be asked for again.
        private static readonly Dictionary<Ref, PriceLoad> Loads = new Dictionary<Ref, PriceLoad>();

        private sealed class PriceLoad
        {
            public Task Pending;
            public int Failures;
            public float RetryAt = float.NegativeInfinity;
        }

        public static IEftSession Session => Singleton<ClientApplication<IEftSession>>.Instance?.GetClientBackEndSession();

        // The hideout and a visit to a trader are game worlds too, not raids. The game keeps the trader's world as the
        // current one after you leave, until the next raid. Their type alone doesn't always tell, so the world is also
        // compared with the ones the game's own controllers hold.
        public static bool InRaid
        {
            get
            {
                if (!Singleton<GameWorld>.Instantiated)
                    return false;
                GameWorld world = Singleton<GameWorld>.Instance;
                if (world == null || Interop.Is<HideoutGameWorld>(world) || Interop.Is<NarrateGameWorld>(world))
                    return false;

                TarkovApplication app = Singleton<ClientApplication<IEftSession>>.Instance?.TryCast<TarkovApplication>();
                return !Interop.IsMenuWorld(world, app);
            }
        }

        public static RagFair OpenFlea
        {
            get
            {
                RagFair ragFair = Session?.RagFair;
                return ragFair != null && ragFair.Available && RagFair.Settings != null ? ragFair : null;
            }
        }

        public static int FreeOffers(RagFair ragFair)
        {
            return ragFair != null ? ragFair.MaxOffersCount - ragFair.MyOffersCount : 0;
        }

        public static bool TraderPricesLoaded
        {
            get
            {
                var session = Session;
                return session?.Traders != null && Unlocked(session).All(Settled);
            }
        }

        // It has its price list, or the last ask failed and it isn't due to be asked again yet.
        private static bool Settled(Trader trader)
        {
            return trader._supplyData != null
                   || Loads.TryGetValue(Interop.Key(trader), out PriceLoad load) && !IsRunning(load) && Time.realtimeSinceStartup < load.RetryAt;
        }

        // Asks for every unlocked trader's price list that's missing, and waits for those already being asked for.
        public static Task LoadTraderPrices()
        {
            var session = Session;
            if (session?.Traders == null)
                return Task.CompletedTask;

            List<Trader> traders = Unlocked(session).ToList();
            Forget(traders);

            var waiting = new List<Task>();
            foreach (Trader trader in traders)
            {
                Task load = LoadOne(session, trader);
                if (!load.IsCompleted)
                    waiting.Add(load);
            }
            return waiting.Count == 0 ? Task.CompletedTask : Task.WhenAll(waiting);
        }

        private static IEnumerable<Trader> Unlocked(IEftSession session)
        {
            return Interop.Items(session.Traders).Where(t => t?.Info != null && t.Info.Available);
        }

        private static bool IsRunning(PriceLoad load)
        {
            return load.Pending != null && !load.Pending.IsCompleted;
        }

        // Drops the traders the game has replaced since.
        private static void Forget(List<Trader> current)
        {
            if (Loads.Count <= current.Count)
                return;

            var keep = new HashSet<Ref>(current.Select(t => Interop.Key(t)));
            foreach (Ref old in Loads.Keys.Where(t => !keep.Contains(t)).ToList())
                Loads.Remove(old);
        }

        private static Task LoadOne(IEftSession session, Trader trader)
        {
            if (trader._supplyData != null)
                return Task.CompletedTask;

            if (!Loads.TryGetValue(Interop.Key(trader), out PriceLoad load))
                Loads[Interop.Key(trader)] = load = new PriceLoad();
            if (IsRunning(load))
                return load.Pending;
            if (Time.realtimeSinceStartup < load.RetryAt)
                return Task.CompletedTask;

            return load.Pending = Ask(session, trader, load);
        }

        private static async Task Ask(IEftSession session, Trader trader, PriceLoad load)
        {
            string why = "the server sent none";
            try
            {
                var result = await MainThread.Await(session.GetSupplyData(trader.Id));
                if (result.Succeed && result.Value != null && trader._supplyData == null)
                    trader._supplyData = result.Value;
            }
            catch (Exception e)
            {
                why = e.Message;
            }

            if (trader._supplyData != null)
            {
                load.Failures = 0;
                return;
            }

            // Waits longer each time a trader keeps failing, so the game's connection isn't used up asking.
            load.Failures++;
            float wait = Math.Min(MaxRetryAfter, RetryAfter * (1 << Math.Min(load.Failures - 1, 5)));
            load.RetryAt = Time.realtimeSinceStartup + wait;
            Plugin.Log.LogWarning($"Could not load prices for trader {trader.Id} ({why}), asking again in {wait:0} s.");
        }

        // The money the player wants flea listings to ask for (and traders to pay in, with Only traders who pay in it).
        internal static string WantedCurrency
        {
            get
            {
                switch (Plugin.PaidIn.Value)
                {
                    case PayIn.Dollars:
                        return Currency.Dollar;
                    case PayIn.Euros:
                        return Currency.Euro;
                    default:
                        return Currency.Rouble;
                }
            }
        }

        // Roubles for one of a currency: the traders' courses, which are the handbook prices the flea itself values
        // money at. 0 until some trader's prices have loaded.
        internal static double RoublesPer(string currency)
        {
            if (currency == Currency.Rouble)
                return 1d;
            var session = Session;
            if (session?.Traders == null)
                return 0d;
            foreach (Trader trader in Interop.Items(session.Traders))
            {
                if (trader?._supplyData != null && trader.CurrencyCourses.TryGetValue(currency, out double rate) && rate > 0d)
                    return rate;
            }
            return 0d;
        }

        // Can't be sold anywhere: the flea bans it and no trader takes it, locked traders included. Goes by the kind of
        // item, so a full bag still counts as sellable. False until the traders are known.
        public static bool NobodyBuys(Item item)
        {
            var traders = Session?.Traders;
            if (item?.Template == null || item.Template.CanSellOnRagfair || traders == null)
                return false;

            bool asked = false;
            foreach (Trader trader in Interop.Items(traders))
            {
                if (trader?.Info?.Settings == null)
                    continue;
                try
                {
                    if (trader.Info.CanBuyItem(item.Template))
                        return false;
                    asked = true;
                }
                catch (Exception)
                {
                    // a modded trader without a list of what it buys
                }
            }
            return asked;
        }

        public static bool BestTrader(Item item, out TraderBid best)
        {
            best = default;
            var session = Session;
            if (session?.Traders == null)
                return false;

            foreach (Trader trader in Unlocked(session))
            {
                if (trader._supplyData == null || trader.Id == FenceId && !Plugin.IncludeFence.Value)
                    continue;
                if (!Interop.Price(trader, item, out int amount, out string currency))
                    continue;

                if (Plugin.OnlyPaidIn.Value && currency != WantedCurrency)
                    continue;

                double rate = trader.CurrencyCourses.TryGetValue(currency, out double r) ? r : 1d;
                double roubles = amount * rate;
                if (roubles > best.Roubles)
                    best = new TraderBid { Trader = trader, Roubles = roubles, Amount = amount, Currency = currency };
            }

            return best.Trader != null;
        }
    }

    internal enum Priority
    {
        Hover,
        Sale,
        Warm
    }

    internal sealed class Ticket
    {
        public Priority Priority;
        public bool StartedAsWarm;
        public readonly TaskCompletionSource<bool> Turn = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        public Ticket(Priority priority)
        {
            Priority = priority;
        }
    }

    internal static class Limiter
    {
        private const int MaxInFlight = 4;
        private const int PerSecond = 20;
        private const int WarmInFlight = 1;
        private const int WarmPerSecond = 3;
        private const long WindowMs = 1000;
        private const int FailuresBeforePause = 3;
        private const long BasePauseMs = 10000;
        private const long MaxPauseMs = 60000;

        private static readonly object Gate = new object();
        private static readonly List<Ticket> Waiting = new List<Ticket>();
        private static readonly Queue<long> Started = new Queue<long>();
        private static readonly Queue<long> WarmStarted = new Queue<long>();
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static readonly System.Threading.Timer Wake = new System.Threading.Timer(_ => Pump(), null, Timeout.Infinite, Timeout.Infinite);
        private static int _running;
        private static int _warmRunning;
        private static int _failures;
        private static long _pausedUntil;

        public static void Succeeded()
        {
            lock (Gate)
                _failures = 0;
        }

        public static void Failed()
        {
            lock (Gate)
            {
                _failures++;
                if (_failures < FailuresBeforePause)
                    return;

                long pause = Math.Min(MaxPauseMs, BasePauseMs << Math.Min(_failures - FailuresBeforePause, 6));
                _pausedUntil = Math.Max(_pausedUntil, Clock.ElapsedMilliseconds + pause);
                Plugin.Log.LogWarning($"{_failures} price requests failed in a row, pausing price requests for {pause / 1000} s.");
            }
        }

        public static void Promote(Ticket ticket, Priority priority)
        {
            if (ticket == null)
                return;

            bool changed = false;
            lock (Gate)
            {
                if (priority < ticket.Priority)
                {
                    ticket.Priority = priority;
                    changed = Waiting.Contains(ticket);
                }
            }
            if (changed)
                Pump();
        }

        public static async Task<T> Run<T>(Ticket ticket, Func<Task<T>> send)
        {
            lock (Gate)
                Waiting.Add(ticket);
            Pump();

            await ticket.Turn.Task;
            try
            {
                return await send();
            }
            finally
            {
                lock (Gate)
                {
                    _running--;
                    if (ticket.StartedAsWarm)
                        _warmRunning--;
                }
                Pump();
            }
        }

        private static void Pump()
        {
            lock (Gate)
            {
                long now = Clock.ElapsedMilliseconds;
                while (Started.Count > 0 && now - Started.Peek() >= WindowMs)
                    Started.Dequeue();
                while (WarmStarted.Count > 0 && now - WarmStarted.Peek() >= WindowMs)
                    WarmStarted.Dequeue();

                if (now < _pausedUntil)
                {
                    if (Waiting.Count > 0)
                        Wake.Change(Math.Max(1L, _pausedUntil - now), Timeout.Infinite);
                    return;
                }

                while (_running < MaxInFlight && Started.Count < PerSecond)
                {
                    bool warmAllowed = _warmRunning < WarmInFlight && WarmStarted.Count < WarmPerSecond;
                    Ticket next = null;
                    foreach (Ticket waiting in Waiting)
                    {
                        if (waiting.Priority == Priority.Warm && !warmAllowed)
                            continue;
                        if (next == null || waiting.Priority < next.Priority)
                            next = waiting;
                    }
                    if (next == null)
                        break;

                    Waiting.Remove(next);
                    _running++;
                    Started.Enqueue(now);
                    if (next.Priority == Priority.Warm)
                    {
                        next.StartedAsWarm = true;
                        _warmRunning++;
                        WarmStarted.Enqueue(now);
                    }
                    next.Turn.SetResult(true);
                }

                if (Waiting.Count == 0 || _running >= MaxInFlight)
                    return;

                long wait = long.MaxValue;
                if (Started.Count >= PerSecond)
                    wait = WindowMs - (now - Started.Peek());
                else if (_warmRunning < WarmInFlight && WarmStarted.Count >= WarmPerSecond)
                    wait = WindowMs - (now - WarmStarted.Peek());
                if (wait != long.MaxValue)
                    Wake.Change(Math.Max(1L, wait), Timeout.Infinite);
            }
        }
    }

    internal static class FleaValue
    {
        private const string FleaRoute = "/betterflea/item-price";
        private const string MarketRoute = "/client/ragfair/itemMarketPrice";
        private const int MostCached = 10000;
        private const float RetryAfter = 10f;
        private const double Unknown = -1d;
        private const int AverageTimeoutMs = 30000;
        public const float KeepFor = 120f;

        private static readonly Func<string, Ticket, Task<double?>> AskFlea = Post;
        private static readonly Func<string, Ticket, Task<double?>> AskAverage = MarketAverage;

        private static readonly Dictionary<string, Entry> Flea = new Dictionary<string, Entry>();
        private static readonly Dictionary<string, Entry> Average = new Dictionary<string, Entry>();
        private static Task<bool> _betterFlea;

        public static bool HasBetterFlea => _betterFlea != null && _betterFlea.IsCompleted && _betterFlea.Result;

        private class Entry
        {
            public double Price;
            public float FetchedAt = float.NegativeInfinity;
            public bool Failed;
            public Task<double> Pending;
            public Ticket Ticket;
        }

        public static async Task<(double Value, bool Exact)> Get(Item item, float maxAge, Priority priority = Priority.Sale)
        {
            if (await BetterFlea())
            {
                double price = await Ask(Flea, Serialize(item), AskFlea, maxAge, priority);
                if (price == Unknown)
                    return (0d, false);
                if (price > 0d)
                    return (price, true);
            }

            return (await GetAverage(item, maxAge, priority), false);
        }

        public static bool TryGet(Item item, out double value)
        {
            value = 0d;
            Task<bool> check = BetterFlea();
            if (!check.IsCompleted)
                return false;

            if (check.Result)
            {
                Entry entry = Peek(Flea, Serialize(item), AskFlea);
                if (entry.Price > 0d)
                {
                    value = entry.Price;
                    return true;
                }
                if (entry.Pending != null)
                    return false;
            }

            return TryAverage(item, out value);
        }

        private static Task<bool> BetterFlea()
        {
            if (_betterFlea != null)
                return _betterFlea;
            if (Market.Session == null)
                return Task.FromResult(false);

            return _betterFlea = Check();

            async Task<bool> Check()
            {
                try
                {
                    await Post("[]", new Ticket(Priority.Hover));
                    Plugin.Log.LogDebug("Better Flea found on the server, flea prices are its own.");
                    return true;
                }
                catch (Exception e)
                {
                    Plugin.Log.LogDebug($"No Better Flea prices on this server ({e.Message}). Using the flea's average prices.");
                    return false;
                }
            }
        }

        private static Task<double?> Post(string body, Ticket ticket)
        {
            return Limiter.Run(ticket, () => Send(body));
        }

        private static async Task<double?> Send(string body)
        {
            var answer = Interop.ReadJson<FleaAnswer>(await Wire.Post(FleaRoute, body))
                         ?? throw new Exception("the server sent nothing back");
            return answer.Price;
        }

        private static Task<double?> MarketAverage(string tpl, Ticket ticket)
        {
            return Limiter.Run(ticket, () => FetchAverage(tpl));
        }

        private static async Task<double?> FetchAverage(string tpl)
        {
            if (Market.Session == null)
                return null;

            string json = Interop.WriteJson(new { templateId = tpl });
            string reply;
            try
            {
                reply = await Wire.Post(MarketRoute, json, AverageTimeoutMs);
            }
            catch (OperationCanceledException)
            {
                throw new TimeoutException("the market prices took too long");
            }

            var answer = Interop.ReadJson<MarketAnswer>(reply);
            return answer != null && answer.Err == 0 ? answer.Data?.Avg : null;
        }

        private static Task<double> Ask(Dictionary<string, Entry> cache, string key, Func<string, Ticket, Task<double?>> ask, float maxAge, Priority priority)
        {
            Entry entry = Find(cache, key);
            if (entry.Pending != null)
            {
                Limiter.Promote(entry.Ticket, priority);
                return entry.Pending;
            }
            if (Time.realtimeSinceStartup - entry.FetchedAt <= (entry.Failed ? Math.Min(maxAge, RetryAfter) : maxAge))
                return Task.FromResult(entry.Failed ? Unknown : entry.Price);
            return Refresh(entry, key, ask, priority);
        }

        private static Entry Peek(Dictionary<string, Entry> cache, string key, Func<string, Ticket, Task<double?>> ask)
        {
            Entry entry = Find(cache, key);
            if (entry.Pending != null)
                Limiter.Promote(entry.Ticket, Priority.Hover);
            else if (Time.realtimeSinceStartup - entry.FetchedAt > (entry.Failed ? RetryAfter : KeepFor))
                Refresh(entry, key, ask, Priority.Hover);
            return entry;
        }

        private static Task<double> Refresh(Entry entry, string key, Func<string, Ticket, Task<double?>> ask, Priority priority)
        {
            var ticket = new Ticket(priority);
            Task<double> running = Run(entry, key, ask, ticket);
            if (!running.IsCompleted)
            {
                entry.Pending = running;
                entry.Ticket = ticket;
            }
            return running;
        }

        private static async Task<double> Run(Entry entry, string key, Func<string, Ticket, Task<double?>> ask, Ticket ticket)
        {
            bool failed = true;
            try
            {
                double? price = await ask(key, ticket);
                if (price != null)
                {
                    entry.Price = Math.Max(0d, price.Value);
                    failed = false;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not get a flea price: {e.Message}");
            }
            finally
            {
                if (failed)
                    Limiter.Failed();
                else
                    Limiter.Succeeded();
                entry.Pending = null;
                entry.Ticket = null;
                entry.Failed = failed;
                entry.FetchedAt = Time.realtimeSinceStartup;
            }

            return failed ? Unknown : entry.Price;
        }

        private static Entry Find(Dictionary<string, Entry> cache, string key)
        {
            if (cache.TryGetValue(key, out Entry entry))
                return entry;

            if (cache.Count >= MostCached)
            {
                float now = Time.realtimeSinceStartup;
                foreach (string old in cache.Where(p => p.Value.Pending == null && now - p.Value.FetchedAt > KeepFor).Select(p => p.Key).ToList())
                    cache.Remove(old);
                if (cache.Count >= MostCached * 3 / 4)
                    cache.Clear();
            }

            return cache[key] = new Entry();
        }

        private static async Task<double> GetAverage(Item item, float maxAge, Priority priority)
        {
            double price = await Ask(Average, item.StringTemplateId, AskAverage, maxAge, priority);
            return price == Unknown ? 0d : Sum(item);
        }

        private static bool TryAverage(Item item, out double price)
        {
            price = 0d;
            Entry entry = Peek(Average, item.StringTemplateId, AskAverage);
            if (entry.Price <= 0d && entry.Pending != null)
                return false;
            price = Sum(item);
            return true;
        }

        private static double Sum(Item item)
        {
            double price = Average.TryGetValue(item.StringTemplateId, out Entry entry) ? entry.Price : 0d;
            if (price <= 0d)
                return 0d;

            return Math.Max(0d, price * Quality(item));
        }

        private static double Quality(Item item)
        {
            if (Interop.Is<Weapon>(item))
                return Math.Round(PartQuality(item), 5);

            double sum = 0;
            int count = 0;
            foreach (Item part in AllItems(item))
            {
                if (!Interop.Same(part, item) && !Attached(part, item))
                    continue;
                if (part.TryGetItemComponent(out ArmorComponent armor) && armor.Repairable.TemplateDurability <= 0)
                    continue;

                sum += PartQuality(part);
                count++;
            }

            return count == 0 ? 1 : Math.Min(Math.Round(sum / count, 5), 1);
        }

        private static double PartQuality(Item item)
        {
            double quality = 1;
            if (item.TryGetItemComponent(out MedKitComponent medKit) && medKit.MaxHpResource > 0)
                quality = medKit.HpResource / medKit.MaxHpResource;
            else if (item.TryGetItemComponent(out RepairableComponent repairable))
                quality = repairable.TemplateDurability > 0 ? Math.Sqrt(repairable.Durability / repairable.TemplateDurability) : 1;
            else if (item.TryGetItemComponent(out FoodDrinkComponent food) && food.MaxResource > 0)
                quality = food.HpPercent / food.MaxResource;
            else if (item.TryGetItemComponent(out KeyComponent key) && key.NumberOfUsages > 0 && key.Template.MaximumNumberOfUsage > 0)
                quality = (key.Template.MaximumNumberOfUsage - key.NumberOfUsages) / (double)key.Template.MaximumNumberOfUsage;
            else if (item.TryGetItemComponent(out ResourceComponent resource) && resource.MaxResource > 0 && resource.Value < resource.MaxResource)
                quality = resource.Value / resource.MaxResource;
            else if (item.TryCast<RepairKit>() is RepairKit repairKit && repairKit.MaxRepairResource > 0)
                quality = repairKit.Resource / repairKit.MaxRepairResource;

            return quality <= 0 ? 0.01 : quality;
        }

        private class FleaAnswer
        {
            public double Price { get; set; }
        }

        private class MarketAnswer
        {
            [JsonName("err")]
            public int Err { get; set; }

            [JsonName("data")]
            public MarketPrices Data { get; set; }
        }

        private class MarketPrices
        {
            [JsonName("avg")]
            public double? Avg { get; set; }
        }

        public static IEnumerable<Item> AllItems(Item root)
        {
            return Interop.Items(root.GetAllItems());
        }

        // The item and its attached parts as the server stores them, without the item's own stack count,
        // so the answer is for one of it.
        private static string Serialize(Item root)
        {
            var ids = new Dictionary<Ref, string>();
            var order = new List<Item>();
            foreach (Item item in AllItems(root))
            {
                if (Interop.Same(item, root) || Attached(item, root))
                {
                    ids[Interop.Key(item)] = (ids.Count + 1).ToString("x24");
                    order.Add(item);
                }
            }

            var parts = new List<object>();
            foreach (Item item in order)
            {
                bool isRoot = Interop.Same(item, root);
                ItemAddress address = item.CurrentAddress;
                var upd = Upd(item, !isRoot);
                parts.Add(new Dictionary<string, object>
                {
                    ["_id"] = ids[Interop.Key(item)],
                    ["_tpl"] = item.StringTemplateId,
                    ["parentId"] = isRoot ? null : ids[Interop.Key(address.Container.ParentItem)],
                    ["slotId"] = isRoot ? null : address.Container.ID,
                    ["upd"] = upd.Count > 0 ? upd : null
                });
            }

            return Interop.WriteJson(parts);
        }

        public static bool Attached(Item item, Item root)
        {
            while (!Interop.Same(item, root))
            {
                ItemAddress address = item.CurrentAddress;
                if (address == null || Interop.Is<GridItemAddress>(address))
                    return false;
                item = address.Container.ParentItem;
                if (item == null)
                    return false;
            }

            return true;
        }

        private static Dictionary<string, object> Upd(Item item, bool withStack)
        {
            var upd = new Dictionary<string, object>();
            if (withStack && item.StackObjectsCount > 1)
                upd["StackObjectsCount"] = item.StackObjectsCount;

            if (item.TryGetItemComponent(out RepairableComponent repairable))
                upd["Repairable"] = new { Durability = Round(repairable.Durability), MaxDurability = Round(repairable.MaxDurability) };
            if (item.TryGetItemComponent(out MedKitComponent medKit))
                upd["MedKit"] = new { HpResource = Round(medKit.HpResource) };
            if (item.TryGetItemComponent(out FoodDrinkComponent food))
                upd["FoodDrink"] = new { HpPercent = Round(food.HpPercent) };
            if (item.TryGetItemComponent(out KeyComponent key) && key.NumberOfUsages > 0)
                upd["Key"] = new { key.NumberOfUsages };
            if (item.TryGetItemComponent(out ResourceComponent resource) && resource.Value < resource.MaxResource)
                upd["Resource"] = new { Value = Round(resource.Value), UnitsConsumed = Round(resource.MaxResource - resource.Value) };
            if (item.TryGetItemComponent(out RepairKitComponent repairKit))
                upd["RepairKit"] = new { Resource = Round(repairKit.Resource) };
            return upd;
        }

        private static double Round(float value)
        {
            return Math.Round(value, 2);
        }
    }
}
