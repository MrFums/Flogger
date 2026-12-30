# Changelog

## 1.2.3

**Both versions**

- With UI Fixes installed, right clicking an empty gear slot showed Quick sell with a price in the millions: it was looking at everything you're wearing. Empty attachment slots on a gun had it too, for the whole gun. Quick sell isn't on empty slots anymore, and Flogger never tries to sell your whole loadout. Thanks to Dark for the report.

## 1.2.2

One version number for SPT 4.1 and 5.0 from now on. They're still separate zips.

**Both versions**

- Quick sell isn't offered anymore on things you can't sell anywhere, like secure containers. The menu used to say "can't be sold, flea locked" with millions after it, which was never real money. They don't count towards the "lost to flea locks" number when you pick a bunch of items either. A full one still gets Quick sell, for the stuff inside.
- The log's quiet now. Flogger was writing every sale to it, and on SPT 5.0 a bunch of "Hook working" lines I'd left in from testing.

**5.0 only**

- Fixed the flea getting stuck after a Quick sell: no categories, loading forever, and only a restart fixed it. It could happen if you'd used "Filter by item" on the flea earlier. Thanks to Sjzz114514 for the report and the logs (issue #6).

**4.1 only**

- New setting **Currency**: flea listings ask for roubles (default), dollars or euros. The price is worked out in roubles as before, then turned into dollars or euros at the game's own exchange rate, the one the flea values money at, so the listing is worth the same and pays the same fee. Something worth less than one dollar or euro isn't listed in it. Thanks to mattpsvreis for the idea (PR #5).
- New setting **Only traders who pay in this currency** (off by default): traders who would pay in another currency are skipped, for example Peacekeeper, or a modded trader who pays in dollars or euros (issue #4).
- Trader prices show in the currency the trader pays in, in the menu and in the question asked when the flea can't take an item. They were shown as their value in roubles, so a trader who pays in dollars looked like it paid in roubles.
- Flea listings cost the fee Flogger shows. SPT's server charged its own fee, which can be much higher, for listings made without the game's add-offer window, so the flea could win a comparison it shouldn't. Flogger now tells the server the game's own fee before listing.
- Quick sell no longer disappears after visiting a trader. The game keeps the trader's scene loaded after you leave, and Flogger took it for a raid, so the menu entry, the Quick sell key and trader prices stayed off until the next raid or a restart.
- The Sell speed setting shows with newer versions of Better Flea's client too. It has a new name since, and Flogger only knew the old one.

## 1.2.1 for SPT 5.0

- Quick sell no longer disappears after visiting a trader. The game keeps the trader's scene loaded after you leave, and Flogger took it for a raid, so the menu entry, the Quick sell key and trader prices stayed off until the next raid or a restart.

## 1.2.0 for SPT 5.0

- New setting **Currency**: flea listings ask for roubles (default), dollars or euros. The price is worked out in roubles as before, then turned into dollars or euros at the game's own exchange rate, the one the flea values money at, so the listing is worth the same and pays the same fee. Something worth less than one dollar or euro isn't listed in it. Thanks to mattpsvreis for the idea (PR #5).
- New setting **Only traders who pay in this currency** (off by default): traders who would pay in another currency are skipped, for example Peacekeeper, or a modded trader who pays in dollars or euros (issue #4).
- Trader prices show in the currency the trader pays in, in the menu and in the question asked when the flea can't take an item. They were shown as their value in roubles, so a trader who pays in dollars looked like it paid in roubles.
- Built for SPT 5.0: everything in 1.1.4 for SPT 4.1, plus the above.
- The Quick sell key works only while the game window is in front, so a key held in another window never sells anything.
- Better Flea's client is recognised by its current name too, so the Sell speed setting shows whenever Better Flea is installed.
- Flea listings cost the fee Flogger shows. SPT 5.0's server charged its own, higher fee (1.5 to 2.6 times as much) for listings made without the game's add-offer window, so the flea could win a comparison it shouldn't. Flogger now tells the server the game's own fee before listing.

## 1.1.4

- Trader prices show again after a raid. Quick sell showed no trader price in the menu, and the first sale after a raid paused while the trader price lists loaded, because they weren't asked for again after the raid.
- A trader whose price list fails to load is asked again later, waiting longer each time it keeps failing (10 seconds, up to 5 minutes), instead of being left out until you restart the game.
- Trader price lists now load in the stash even with **Show where it goes in the menu** off, so a sale doesn't wait for them.

## 1.1.3

- Fixed the game losing its connection to the server ("Unable to complete SSL connection", Curl error 35) after a while with Flogger installed, mostly without Better Flea. The game's own connection stops working after about 1,600 requests in one session, however slowly they are sent, and Flogger's price checks used it. Flogger now asks for flea prices over SPT's separate connection, so the game's connection is left alone.
- Flogger no longer prices your whole stash in the background every 10 minutes. Prices are fetched for the item you hover, and fresh for every item when you Quick sell, so the server console isn't flooded with price requests.
- Quick sell never lists an item at an old price: if its price can't be fetched fresh, the item is handled the way "If the flea cannot take an item" says. With Better Flea, a failed Better Flea price no longer falls back to the base game's average.
- Without Better Flea, guns are no longer overpriced. The flea's average for a gun is already for a whole gun, so adding its parts on top counted them twice (an SVD came out at about twice its price). A gun is now priced like the server judges a listing: the average for the gun itself, adjusted for condition.

## 1.1.2

- Price requests are now rate limited, for both Better Flea prices and the flea's average prices. Bursts of them could break the game's connection to the server (SSL errors, the game freezing, the profile not saving).
  - The background price check of your stash now goes one request at a time, at most 3 a second. It takes a few minutes on a big stash, which you don't see.
  - Pricing a sale is limited to 4 at a time and 20 a second.
  - The item you hover always goes first, and an item already waiting in the background moves up when you hover it or sell it.
- A price request that fails is retried after about 10 seconds instead of keeping the old price for minutes.
- After 3 failed price requests in a row all price requests pause for 10 seconds, doubling up to a minute while they keep failing, so a struggling connection is left alone instead of hammered. One item without a price no longer stops the others.
- A market price request that never answers gives up after 30 seconds.

## 1.1.1

- New setting **Quick sell position in the item menu**: under Inspect (default), under Add to wishlist, or at the bottom, so a click meant for Open can't sell a whole box. Bottom stays last even with Fika's Send entry.

## 1.1.0

- **Quick sell key**: hold Space (changeable in F12) and left click an item to sell it to the best trader, or right click to list it on the flea. If the flea can't take it (no free offer slots, banned, not found in raid...), you get the same question as from the menu and can sell it to the trader instead.
- New setting to hide Quick sell from the item menu, for if you only want to use the key.
- Several of the same item at the same price now go up as one stacked flea offer, using one offer slot, the way the game lists several at once.
- With Better Flea on Near instant, the flea is picked whenever it pays more than the best trader. The 10% margin is only used for slower listings or without Better Flea.
- Neater settings: the listing price slider only shows on Custom (or without Better Flea), the margin only when it's used, and settings are in a sensible order.

## 1.0.0

First release.

- **Quick sell** in the item menu, under Inspect, for items in your stash and on you (worn gear and what's loose in it). One click sells to the flea or the trader who pays the most, whichever leaves you with more.
- The menu shows where it's going and for how much: `Quick sell (flea ~8,851 ₽)`, `Quick sell (Therapist 4,662 ₽)`, or `Quick sell (13 items, ~1,965,457 ₽)` for a selection or a full bag. Prices are fetched ahead of time, so the label is right the first time the menu opens.
- Flea listings go at 85% of the item's flea value by default, the fastest a listing sells with Better Flea. With Better Flea installed, a **Sell speed** setting picks Near instant (85%), Fast (90%), Normal (100%) or Max profit (110%); without it, or on Custom, a % slider sets the price. The listing fee is worked out with the game's own formula and taken off when comparing.
- The flea only wins if it pays at least 10% more than the best trader (a setting), since flea money comes later by mail.
- Made to be used with Better Flea, works fine without it. With Better Flea on the server, the flea value is Better Flea's own price for that exact item, the same one Price Index shows. Without it, the flea value is the base game's flea average adjusted for condition, a gun from its parts.
- The best trader is priced the way their sell screen prices it (condition, loyalty level, currency). Fence can be left out.
- Works with UI Fixes multi-select: the whole selection sells, each item wherever it fetches the most.
- A bag or rig with things in it asks first, then sells what's inside (the deepest first) and the empty bag or rig after.
- When there aren't enough free flea offer slots or roubles for the fees, they go to the items that gain the most over the trader first.
- Anything the flea would pay most for but can't take (banned, not found in raid, no free slots...) is listed with the reason and how much less the traders pay, and you're asked before it's sold to them. A setting can make it always sell to the trader, or always keep it.
- Items no one will buy say so in the menu: `Quick sell (can't be sold)`.
- When the flea is locked (under flea level, or an item Better Flea won't take yet) the menu still shows what the flea would have paid: `Quick sell (Ragman 32,320 ₽, flea locked ~45,000 ₽)`, or for a selection `~X ₽ lost to flea locks`.
- Traders are sold to with the same request their sell screen sends, flea listings go through the same call as the Add offer window, so the server and Better Flea apply all their usual rules.
