using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System;
using Comfort.Common;
using EFT.Communications;
using EFT.InventoryLogic;
using EFT.Trading;
using EFT.UI.Ragfair;
using EFT.UI;
using EFT;

namespace Flogger
{
    internal sealed class Sale
    {
        public Item Item;
        public string Name;
        public int Count;

        public TraderBid Trader;
        public bool HasTrader => Trader.Trader != null;

        // ListPrice is in roubles; Ask is the same price in the money the listing asks for (see Currency)
        public int ListPrice;
        public int Ask;
        public int Fee;
        public bool FeeKnown;
        public double FleaNet;
        public bool FleaPossible;
        public bool FleaBanned;
        public bool FleaClosed;
        public bool FleaWouldWin;

        public bool FleaLocked => !ToFlea && FleaWouldWin && (FleaClosed || FleaBanned);
        public string FleaRefusal;

        public bool ToFlea;

        // Loose copies of an item at the same price go up as one offer, the way the game lists several at once.
        public string Offer => FleaValue.AllItems(Item).Skip(1).Any() ? Item.Id.ToString() : $"{Item.StringTemplateId}:{ListPrice}";

        // fleaFirst: the flea is wanted whatever a trader pays, so anything it can't take is asked about.
        public static Sale For(Item item, double fleaValue, RagFair ragFair, ItemController controller, SellTo where, bool fleaFirst = false)
        {
            var sale = new Sale { Item = item, Name = QuickSeller.Name(item), Count = Math.Max(1, item.StackObjectsCount) };
            if (where != SellTo.FleaOnly)
                Market.BestTrader(item, out sale.Trader);
            if (where == SellTo.TradersOnly)
                return sale;
            if (Market.NobodyBuys(item))
            {
                sale.FleaRefusal = QuickSeller.NoBuyer;
                return sale;
            }

            if (fleaValue > 0d)
            {
                // Worked out in roubles, asked in the chosen money. The rouble price is taken back from the amount
                // asked, so the fee and the comparison use what the listing really asks.
                double rate = Market.RoublesPer(Market.WantedCurrency);
                sale.Ask = rate > 0d ? (int)Math.Round(QuickSeller.ListPrice(fleaValue) / rate) : 0;
                sale.ListPrice = (int)Math.Round(sale.Ask * rate);
            }

            if (sale.Ask > 0)
            {
                try
                {
                    sale.Fee = (int)Math.Ceiling(PriceCalculator.CalculateTaxPrice(item, sale.Count, sale.ListPrice, false));
                    sale.FeeKnown = true;
                }
                catch (Exception)
                {
                    // the fee needs the flea's settings, which a player under flea level may not have
                }
                sale.FleaNet = (double)sale.ListPrice * sale.Count - sale.Fee;
            }

            sale.FleaWouldWin = fleaFirst
                                || sale.FleaNet > 0d && (!sale.HasTrader || sale.FleaNet >= sale.Trader.Roubles * (1d + Plugin.MarginPercent / 100d));

            if (ragFair == null)
            {
                sale.FleaRefusal = "the flea market isn't open to you";
                sale.FleaClosed = true;
                return sale;
            }

            // The game's own check (examined, banned, found in raid, empty...). Better Flea adds its bans and
            // purchase lock to it.
#if SPT5
            bool can = ragFair.CanBeSelectedAtRagfair(item, controller, out string error);
#else
            bool can = RagFair.CanBeSelectedAtRagfair(item, controller, out string error);
#endif
            if (!can)
            {
                sale.FleaRefusal = string.IsNullOrEmpty(error) ? "can't be listed on the flea" : error;
                sale.FleaBanned = true;
            }
            else if (fleaValue <= 0d)
                sale.FleaRefusal = "no flea price for it";
            else if (sale.Ask <= 0)
                sale.FleaRefusal = Market.RoublesPer(Market.WantedCurrency) > 0d
                    ? $"it's worth less than {QuickSeller.AskMoney(1)} on the flea"
                    : "the exchange rate isn't known yet";
            else if (sale.FleaNet <= 0d)
                sale.FleaRefusal = "the flea fee is more than it would sell for";
            else
                sale.FleaPossible = true;

            return sale;
        }
    }

    internal static class QuickSeller
    {
        internal const string NoBuyer = "the flea won't take it and no trader buys it";
        private const string StillFull = "it still has things in it";
        private const float SaleMaxAge = 15f;

        private static bool _busy;

        public static ItemController PlayerController => Interop.ControllerOf(ItemUiContext.Instance);

        public static Stash PlayerStash =>
            PlayerController?.TryCast<InventoryController>()?.Inventory?.Stash ?? Market.Session?.Profile?.Inventory?.Stash;

        public static Item PlayerEquipment =>
            PlayerController?.TryCast<InventoryController>()?.Inventory?.Equipment ?? Market.Session?.Profile?.Inventory?.Equipment;

        // The game's own notifications: SPT 5.0 needs every argument given (a left-out colour would be a null).
        public static void Warn(string text)
        {
            NotificationManager.DisplayWarningNotification(text, ENotificationDurationType.Default);
        }

        public static void Tell(string text)
        {
#if SPT5
            NotificationManager.DisplayMessageNotification(text, ENotificationDurationType.Default, ENotificationIconType.Default,
                new Il2CppSystem.Nullable<UnityEngine.Color>(), true);
#else
            NotificationManager.DisplayMessageNotification(text);
#endif
        }

        public static int ListPrice(double fleaValue)
        {
            return Math.Max(1, (int)Math.Floor(fleaValue * Plugin.ListingPercent / 100d));
        }

        public static void Plan(List<Sale> sales, int freeOffers, double roubles, SellTo where)
        {
            var offers = new HashSet<string>();
            foreach (Sale sale in sales.Where(s => s.FleaPossible && (where == SellTo.FleaOnly || s.FleaWouldWin))
                         .OrderByDescending(s => s.FleaNet - s.Trader.Roubles))
            {
                bool newOffer = !offers.Contains(sale.Offer);
                if (newOffer && freeOffers <= 0)
                    sale.FleaRefusal = "no free flea offer slots";
                else if (roubles < sale.Fee)
                    sale.FleaRefusal = "not enough roubles in your stash for the flea fee";
                else
                {
                    sale.ToFlea = true;
                    if (offers.Add(sale.Offer))
                        freeOffers--;
                    roubles -= sale.Fee;
                }
            }
        }

        public static async void Sell(List<Item> picked, SellTo where, bool fleaFirst = false)
        {
            if (_busy)
            {
                Warn("Quick sell is still busy with the last sale.");
                return;
            }

            _busy = true;
            try
            {
                await SellAll(picked, where, fleaFirst);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Quick sell failed: {e}");
                Warn("Quick sell failed, see BepInEx\\LogOutput.log.");
            }
            finally
            {
                _busy = false;
            }
        }

        public static string Unsellable(Item item, Stash stash, ItemController controller, bool full = false)
        {
            if (item == null || stash == null || controller == null)
                return "not available";
            if (Interop.Is<Money>(item))
                return "it's money";
            if (item.QuestItem)
                return "quest item";
            if (!InInventory(item, stash))
                return "only items in your stash or on you can be sold";
            if (item.PinLockState != EItemPinLockState.Free)
                return "it's pinned or locked";
            if (!full && HasContents(item))
                return StillFull;
            if (!HasContents(item) && Market.NobodyBuys(item))
                return NoBuyer;

            var remove = ItemManipulator.Remove(item, controller, simulate: true);
            return remove.Failed ? remove.Error?.ToString() ?? "it can't be moved right now" : null;
        }

        public static bool HasContents(Item item)
        {
            CompoundItem compound = item?.TryCast<CompoundItem>();
            if (compound?.Grids == null)
                return false;
            foreach (var grid in compound.Grids)
            {
                if (grid != null && Interop.Items(grid.Items).Any())
                    return true;
            }
            return false;
        }

        private static IEnumerable<Item> Parents(Item item)
        {
            return Interop.Items(item.GetAllParentItems());
        }

        public static List<Item> Sellable(List<Item> picked, Stash stash, ItemController controller, List<string> problems)
        {
            var chosen = new Dictionary<Ref, Item>();
            foreach (Item item in picked.Where(i => i != null))
                chosen[Interop.Key(item)] = item;

            var items = new List<Item>();
            foreach (Item item in chosen.Values)
            {
                if (Parents(item).Any(parent => chosen.ContainsKey(Interop.Key(parent))))
                    continue;

                string why = Unsellable(item, stash, controller, true);
                if (why != null)
                    problems?.Add($"{Name(item)}: {why}");
                else
                    items.Add(item);
            }
            return items;
        }

        public static List<Item> WithContents(List<Item> items)
        {
            var all = new List<Item>(items);
            foreach (Item item in items.Where(HasContents))
                all.AddRange(Contents(item));
            return all;
        }

        private static IEnumerable<Item> Contents(Item container)
        {
            return FleaValue.AllItems(container).Where(i => !Interop.Same(i, container) && Interop.Is<GridItemAddress>(i.CurrentAddress)).ToList();
        }

        private static async Task SellAll(List<Item> picked, SellTo where, bool fleaFirst)
        {
            ItemController controller = PlayerController;
            Stash stash = PlayerStash;
            var problems = new List<string>();
            var done = new List<string>();

            List<Item> items = Sellable(picked, stash, controller, problems);
            List<Item> full = items.Where(HasContents).ToList();
            if (full.Count > 0 && !await ConfirmContents(full))
            {
                foreach (Item item in full)
                {
                    items.Remove(item);
                    problems.Add($"{Name(item)}: {StillFull}");
                }
            }

            // what's inside first, the deepest first, so each bag or rig is empty by the time it's sold
            var waves = items
                .SelectMany(item => Contents(item).Select(inside => (Depth: Depth(inside, item), Item: inside)).Prepend((Depth: 0, Item: item)))
                .GroupBy(entry => entry.Depth, entry => entry.Item)
                .OrderByDescending(wave => wave.Key);
            foreach (var wave in waves)
                await SellWave(wave.ToList(), stash, controller, done, problems, where, fleaFirst);

            Report(done, problems);
        }

        private static int Depth(Item item, Item root)
        {
            int depth = 0;
            foreach (Item parent in Parents(item))
            {
                depth++;
                if (Interop.Same(parent, root))
                    break;
            }
            return depth;
        }

        private static async Task<bool> ConfirmContents(List<Item> full)
        {
            ItemUiContext context = ItemUiContext.Instance;
            if (context == null)
                return false;

            int inside = full.Sum(item => Contents(item).Count());
            bool one = full.Count == 1;
            string text = $"{(one ? Name(full[0]) : $"{full.Count} of these")} still {(one ? "has" : "have")} {inside} item{(inside == 1 ? "" : "s")} inside.\n\n"
                          + "Sell everything inside too? Each item goes wherever it fetches the most, then the empty "
                          + (one ? "container is" : "containers are") + " sold.";
#if SPT5
            return await MainThread.Await(context.ShowMessageWindow(out _, text, "Quick sell", false, false));
#else
            return await context.ShowMessageWindow(out _, text, "Quick sell");
#endif
        }

        private static async Task SellWave(List<Item> wave, Stash stash, ItemController controller, List<string> done, List<string> problems,
            SellTo where, bool fleaFirst)
        {
            var items = new List<Item>();
            foreach (Item item in wave)
            {
                await WaitWhile(() => Unsellable(item, stash, controller) == StillFull);
                string why = Unsellable(item, stash, controller);
                if (why != null)
                    problems.Add($"{Name(item)}: {why}");
                else
                    items.Add(item);
            }
            if (items.Count == 0)
                return;

            await Market.LoadTraderPrices();
            IEftSession session = Market.Session;
            RagFair ragFair = Market.OpenFlea;
            bool flea = ragFair != null && where != SellTo.TradersOnly;

            var values = items.Select(item => flea ? FleaValue.Get(item, SaleMaxAge) : Task.FromResult((0d, false))).ToList();
            await Task.WhenAll(values);

            var all = new List<Sale>();
            for (int i = 0; i < items.Count; i++)
            {
                (double value, bool exact) = values[i].Result;
                Sale sale = Sale.For(items[i], value, ragFair, controller, where, fleaFirst);
                if (value > 0d)
                    Plugin.Log.LogDebug($"{sale.Name}: flea value {Money(value)} ({(exact ? "Better Flea" : "base game")}), "
                                       + $"listing price {AskMoney(sale.Ask)}, fee {Money(sale.Fee)}");
                all.Add(sale);
            }
            Plan(all, Market.FreeOffers(ragFair), Roubles(stash), where);

            var sales = new List<Sale>();
            var refused = new List<Sale>();
            foreach (Sale sale in all)
            {
                if (!sale.ToFlea && !sale.HasTrader)
                    problems.Add(sale.FleaBanned && where == SellTo.WhoeverPaysMost
                        ? $"{sale.Name}: can't be sold anywhere, the flea won't take it ({sale.FleaRefusal}) and no trader buys it"
                        : $"{sale.Name}: {sale.FleaRefusal ?? "no trader buys this"}");
                else if (!sale.ToFlea && sale.FleaWouldWin)
                    refused.Add(sale);
                else
                    sales.Add(sale);
            }

            foreach (var group in sales.Where(s => !s.ToFlea).GroupBy(s => Interop.Key(s.Trader.Trader)))
                await SellToTrader(session, group.First().Trader.Trader, group.ToList(), done, problems);

            foreach (var offer in sales.Where(s => s.ToFlea).GroupBy(s => s.Offer))
            {
                List<Sale> group = offer.ToList();
                Sale first = group[0];
                await ListOnFlea(ragFair, group, stash);
                int listed = group.Where(s => !StillOwned(s.Item, stash)).Sum(s => s.Count);
                if (listed > 0)
                    done.Add($"{first.Name}{(listed > 1 ? $" x{listed}" : "")} listed on the flea for {AskMoney(first.Ask)}{(listed > 1 ? " each" : "")} "
                             + $"(fee {Money(group.Sum(s => s.Fee))})");

                foreach (Sale sale in group.Where(s => StillOwned(s.Item, stash)))
                {
                    sale.ToFlea = false;
                    sale.FleaRefusal = "the flea didn't take it";
                    if (where != SellTo.FleaOnly && Market.BestTrader(sale.Item, out sale.Trader))
                        refused.Add(sale);
                    else
                        problems.Add($"{sale.Name}: {sale.FleaRefusal}");
                }
            }

            if (refused.Count > 0 && await SellRefusedToTraders(refused))
            {
                foreach (var group in refused.GroupBy(s => Interop.Key(s.Trader.Trader)))
                    await SellToTrader(session, group.First().Trader.Trader, group.ToList(), done, problems);
            }
            else
            {
                foreach (Sale sale in refused)
                    problems.Add($"{sale.Name}: {sale.FleaRefusal}");
            }
        }

        private static async Task<bool> SellRefusedToTraders(List<Sale> refused)
        {
            if (Plugin.IfFleaRefuses.Value != FleaRefused.Ask)
                return Plugin.IfFleaRefuses.Value == FleaRefused.SellToTrader;

            ItemUiContext context = ItemUiContext.Instance;
            if (context == null)
                return false;

            double total = refused.Sum(s => s.Trader.Roubles);
            var text = new StringBuilder(refused.Count == 1
                ? $"Sell it to {refused[0].Trader.Trader.LocalizedName} for {Money(refused[0].Trader)} instead? The flea can't take it."
                : $"Sell {refused.Count} items to traders for {Money(total)} instead? The flea can't take them.");

            double lost = refused.Sum(s => Math.Max(0d, s.FleaNet - s.Trader.Roubles));
            if (lost >= 1d)
                text.Append($"\nYou'd get about {Money(lost)} less than on the flea.");

            foreach (var reason in refused.GroupBy(s => s.FleaRefusal))
            {
                text.Append("\n\n").Append(char.ToUpper(reason.Key[0])).Append(reason.Key.Substring(1)).Append(':');
                foreach (var same in reason.GroupBy(s => (s.Name, Interop.Key(s.Trader.Trader))))
                {
                    int count = same.Count();
                    text.Append('\n').Append(same.Key.Name).Append(count > 1 ? $" x{count}" : "")
                        .Append(" - ").Append(same.First().Trader.Trader.LocalizedName).Append(' ').Append(Money(same.Sum(s => s.Trader.Amount), same.First().Trader.Currency));
                }
            }

#if SPT5
            return await MainThread.Await(context.ShowScrolledMessageWindow(out _, text.ToString(), "Quick sell", false, false));
#else
            return await context.ShowScrolledMessageWindow(out _, text.ToString(), "Quick sell");
#endif
        }

        private static async Task SellToTrader(IEftSession session, Trader trader, List<Sale> sales, List<string> done, List<string> problems)
        {
            var selling = new List<Sale>();
            int total = 0;
            foreach (Sale sale in sales)
            {
                if (!Interop.Price(trader, sale.Item, out int amount, out _))
                {
                    problems.Add($"{sale.Name}: {trader.LocalizedName} won't buy it any more");
                    continue;
                }
                total += amount;
                selling.Add(sale);
            }
            if (selling.Count == 0)
                return;

            var finished = new TaskCompletionSource<IResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            session.ConfirmSell(trader.Id, Interop.ForSale(selling), total, Interop.Answer(result => finished.TrySetResult(result)));
            IResult outcome = await finished.Task;

            if (outcome == null || !outcome.Succeed)
            {
                string error = outcome?.Error;
                problems.Add($"{trader.LocalizedName} refused the sale{(string.IsNullOrEmpty(error) ? "" : ": " + error)}");
                return;
            }

            foreach (Sale sale in selling)
                trader.Info.SetSoldToTraderItem(sale.Item.StringTemplateId, sale.Count);

            Singleton<GUISounds>.Instance?.PlayUISound(EUISoundType.TradeOperationComplete);
            done.Add($"{(selling.Count == 1 ? selling[0].Name : $"{selling.Count} items")} sold to {trader.LocalizedName} for {Money(total, trader)}");
        }

        private static async Task ListOnFlea(RagFair ragFair, List<Sale> sales, Stash stash)
        {
            // SPT's server charges its own, higher listing fee unless the client told it the fee first. Tell it the
            // game's own fee, the one Flogger compared with. Never a fee it couldn't work out (that would be 0).
            if (sales.All(s => s.FeeKnown))
                await ReportFee(sales);

            var requirement = new BarterTemplate { _tpl = Market.WantedCurrency, count = sales[0].Ask };
            var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            DropEmptySearch(ragFair);
            bool loading = ragFair.GettingOffers;
            ragFair.AddOffer(false, Interop.Strings(sales.Select(s => s.Item.Id.ToString()).ToArray()), Interop.Requirements(requirement),
                Interop.Act(() => finished.TrySetResult(true)));
            await finished.Task;
            if (!loading)
                Unstick(ragFair);

            // AddOffer only says it's done, not whether it worked: the items leaving the inventory are the answer
            await WaitWhile(() => sales.Any(s => StillOwned(s.Item, stash)));
        }

        // The game goes through your own offers again after a listing. If a "Filter by item" search is still marked as on
        // from the last flea visit but its item is gone, that step fails on the empty id (issue #6).
        private static void DropEmptySearch(RagFair ragFair)
        {
            try
            {
                if (ragFair.CancellableFilters.IsActive(EFilterType.FilterSearch) && string.IsNullOrEmpty(ragFair.FilterRule.FilterSearchId))
                    ragFair.CancellableFilters.RemoveFilter(EFilterType.FilterSearch, false);
            }
            catch (Exception e)
            {
                Plugin.Log.LogDebug($"Couldn't clear the flea's old search: {e.Message}");
            }
        }

        // If that step fails anyway, the flea stays marked as loading and asks for no offers until the game restarts.
        private static void Unstick(RagFair ragFair)
        {
            if (!ragFair.GettingOffers)
                return;
            ragFair.GettingOffers = false;
            Plugin.Log.LogDebug("The flea was still marked as loading after a listing, cleared.");
        }

        private const string FeeRoute = "/client/ragfair/offerfees";

        // The server keeps it for the offer's first item and uses it when that offer arrives.
        private static async Task ReportFee(List<Sale> sales)
        {
            try
            {
                string json = Interop.WriteJson(new
                {
                    id = sales[0].Item.Id.ToString(),
                    tpl = sales[0].Item.StringTemplateId,
                    count = sales.Sum(s => s.Count),
                    fee = sales.Sum(s => s.Fee)
                });
                await Wire.Post(FeeRoute, json, 10000);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Couldn't tell the server the flea fee, so it charges its own: {e.Message}");
            }
        }

        private static async Task WaitWhile(Func<bool> condition)
        {
            for (int i = 0; i < 20 && condition(); i++)
                await Task.Delay(50);
        }

        private static bool StillOwned(Item item, Stash stash)
        {
            return item.CurrentAddress != null && InInventory(item, stash);
        }

        private static bool InInventory(Item item, Stash stash)
        {
            // GetRootItem() stops at the grid an item sits in, so walk every parent. By id, in case the screen
            // holds its own copy.
            string stashId = stash.Id.ToString();
            if (item.Id.ToString() != stashId && Parents(item).Any(parent => parent.Id.ToString() == stashId))
                return true;

            Item equipment = PlayerEquipment;
            if (equipment == null)
                return false;
            string equipmentId = equipment.Id.ToString();
            // everything you wear is an item to the game too, and the flea allows it
            if (item.Id.ToString() == equipmentId)
                return false;
            Item holder = item.CurrentAddress?.Container?.ParentItem;
            if (holder != null && holder.Id.ToString() == equipmentId)
                return true;
            return Interop.Is<GridItemAddress>(item.CurrentAddress) && Parents(item).Any(parent => parent.Id.ToString() == equipmentId);
        }

        public static double Roubles(Stash stash)
        {
            return stash == null ? 0d : FleaValue.AllItems(stash).Where(i => i.StringTemplateId == Currency.Rouble).Sum(i => (double)i.StackObjectsCount);
        }

        private static void Report(List<string> done, List<string> problems)
        {
            foreach (string line in done)
                Tell(line);

            foreach (string line in problems.Take(3))
                Warn("Not sold - " + line);
            if (problems.Count <= 3)
                return;

            Warn($"...and {problems.Count - 3} more not sold, see BepInEx\\LogOutput.log.");
            foreach (string line in problems)
                Plugin.Log.LogInfo("Not sold - " + line);
        }

        public static string Name(Item item)
        {
            return item.ShortName.Localized();
        }

        private static string Number(double amount)
        {
            return Math.Round(amount).ToString("N0", CultureInfo.InvariantCulture);
        }

        public static string Money(double roubles)
        {
            return Number(roubles) + " ₽";
        }

        // an amount of the money flea listings ask for
        public static string AskMoney(int amount)
        {
            return Money(amount, Market.WantedCurrency);
        }

        // roubles, shown about in the money flea listings ask for
        public static string FleaMoney(double roubles)
        {
            string currency = Market.WantedCurrency;
            double rate = Market.RoublesPer(currency);
            return rate > 1d ? Money((int)Math.Round(roubles / rate), currency) : Money(roubles);
        }

        // what a trader pays, in its own currency
        public static string Money(TraderBid bid)
        {
            return Money(bid.Amount, bid.Currency);
        }

        public static string Money(int amount, string currency)
        {
            if (currency == Currency.Dollar)
                return "$" + Number(amount);
            if (currency == Currency.Euro)
                return "€" + Number(amount);
            return Money((double)amount);
        }

        private static string Money(int amount, Trader trader)
        {
            switch (trader.Settings.Currency)
            {
                case ECurrencyType.USD:
                    return "$" + Number(amount);
                case ECurrencyType.EUR:
                    return "€" + Number(amount);
                default:
                    return Money(amount);
            }
        }
    }
}
