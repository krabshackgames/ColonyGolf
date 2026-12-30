# Colony Golf changelog

## v1.4.0
- Tee times and groups: golfers play in groups of up to 4 by default (adjustable from 1 to 6), with tee times 1 RimWorld hour apart by default (adjustable from 0.5 to 2 hours).
- Group etiquette: groups take turns, with tee shots first and then the golfer furthest from the hole, travel together, and wait for the hole ahead to clear before teeing off.
- Shared carts: up to 2 golfers in the same group share a golf cart.
- Stray ball hits: flying golf balls can occasionally give a bystander, or a different golfer standing near where it lands, a minor bruise, but never the golfer who hit the shot. Putts, shots caught by nets, and balls that finish in the cup never hit anyone. This can be turned off in Mod Settings.
- Golf club self-defense: colonists wearing a golf club set can swing a club in melee without replacing their held weapon. It's their main attack when they have no other weapon; each swing shows the club in the golfer's hand, and the combat log names the golf club.
- New Mod Settings: "Max group size", "Tee time spacing", and "Stray golf balls can hit bystanders".
- Existing saves from v1.3 still work.

## v1.3.0
- The golf scoreboard and golf bag rack can now be built from wood, metal or stone.
- Golf holes have a new "Practice only" button. Practice-only holes are left out of the course, and colonists and guests use them for putting practice, so you can build a practice putting green with several holes.
- Golf balls no longer fly through roofs or over roofed walls (balls bounce off roofed walls and roof edges while still clearing unroofed outdoor walls, and covered tee boxes shoot cleanly out onto the fairway).
- New buildable Golf Net Post (Architect > Golf): place two posts in a straight line up to 6 tiles apart and a tall driving-range safety net automatically stretches between them to catch stray drives, with no extra buildings needed in between.

## v1.2.0
- Fixed a red error in the log from golf tree and hedge planting (reported with Smarter Construction installed).
- Fixed golf hedges sometimes planting a tree instead.
- New golf hedge plant with fresh painted art that matches RimWorld's style. Bushes, brambles and berry bushes are still in the right-click menu.
- Putts that end in water now count as a water hazard.
- New for modders: other mods can now mark their own terrain or objects as fairway, rough, bunker, water or lost ball. See `docs/MODDERS.md`.
  - The extension is `ColonyGolf.GolfSurfaceExtension`, and its surfaces are `Fairway`, `Rough`, `Bunker`, `Water` and `LostBall`. It needs no Harmony and no load order.

## v1.1.0
Guest golfers: optional support for Hospitality and Hotels and Recreation. Colony Golf still loads and works exactly the same with neither mod; saves from v1.0.x are compatible (every new saved value has a default).
- How guests find golf: no Harmony patches, no hard dependency, no load order, no compile-time reference to either mod. Colony Golf detects each mod at run time (`ModsConfig.IsActive` plus a type lookup) and talks to them with guarded reflection. If anything isn't found it logs one line and the guest support just stays off.
  - Hospitality (`Orion.Hospitality`): its recreation picker already tries every joy giver, so our existing golf joy giver now says yes for its guests. Hospitality's own forbid rules keep guests inside their guest area; a forbidden tee or hole is closed to them.
  - Hotels and Recreation (`ROBTRG.HotelsAndRecreation`): golf registers itself in its documented `HotelHooks.GuestActivities` list, so guests pick it like walks and skygazing, only on tees and holes inside the hotel area and their package's zones.
- Guests play a practice hole or the course (70% course when both are open) with their own golf level (the same pawn always gets the same level, 3 to 14, 6% chance of a pro) and normal-quality clubs, on the same shots, wind and weather as colonists. After two holes they stop once their joy is nearly full, and rest about an hour and a half before the next round. They won't start when very hungry or tired, leaving, hurt, in a mental break, during bad weather, or during a tournament.
- A new job, `ColonyGolf_PlayGuest`, runs guest rounds through the existing golf driver, with guest scoring kept separate: no colonist levels, XP, records, leaderboard or champion changes, and no carts. Golf's usual mood boosts apply to guests (that's what Hospitality and Hotels and Recreation use to rate a stay); a hole in one gets a letter.
- Green fee: a small fee per hole (6 silver, a bit more on a better course, scaled by the green fee multiplier; half the visiting golfers' rate) when the guest has silver to spare, and they play free if not. Hospitality guests pay from their inventory (the silver drops by a bag rack for colonists to haul, like their other purchases); Hotels and Recreation guests pay through `HotelApi.Sell` (recreation, admission), so it shows up in the hotel's books.
- Scorecards: guest rounds appear live on the scoreboard's inspect text and in Tournament History as a teal GUESTS row (separate from visitors, both can be live at once). A stay is archived when the group leaves; only the 12 newest guest entries are kept.
- Mod settings (Options > Mod settings > Colony Golf): a new "Guests from other mods" section shows which of the two mods was found and has "Let guests play golf" and "Guests pay a small green fee" (both on by default) and a reset button. The window now scrolls. The existing green fee multiplier also scales guest fees.
- Dev tools: a new entry on a course tee, "Guests: who can golf right now", lists every guest from those mods and why they can or can't golf.
- Validator: now also checks that the About file has no dependency or load order for those mods, the project and source have no reference to them or to Harmony, and the built DLLs have no assembly reference to them.
- Pre-release review (checked against the shipped assemblies and public source of Hospitality (Continued) 1.2.0 and Hotels and Recreation 5.0.4, for both 1.6 and 1.7): every type, field and method signature we bind by name exists. Hardening from it: package ids are matched without regard to case; guests' resting balls are also kept inside their allowed area (Hospitality guest area); a tee or hole forbidden mid-round now ends a guest's round for Hotels and Recreation guests too; the joy giver's guest branch can no longer raise repeated errors (one logged error at most); the settings window says when a guest mod is installed but its version isn't supported.
- Not tested in game: this was written and compiled against both mods' public source and API, but not run with them installed (no game or mod DLLs in the build environment). See INSTALL.md for a test checklist.

## v1.0.1
Fixed a red error when a colonist finished building a golf bag rack (RimWorld 1.7.5028).
- Cause: the rack is a storage building, but its def used the default blueprint class. The construction frame never got storage settings, and Frame.CompleteConstruction called StorageSettings.CopyFrom with a null source.
- Fix: the rack now uses Blueprint_Storage and a storage group tag, same pattern as vanilla shelves. The rack also creates its settings in PostMake and, for older saves, after load if they are missing.
- No other building in the mod is a storage building. The validator now checks that storage buildings have Blueprint_Storage and default or fixed storage settings.
- Art only: redrawn Workshop preview (`About/Preview.png`): a lit top-down course with a dogleg fairway, pond, bunker, trees, the mod's own tee, flag, rack, cart, windsock, scoreboard and trophy, a ball in flight, and a new COLONY GOLF logo (Fraunces Black and Josefin Sans, SIL OFL 1.1). Under 1 MB for Steam. Source: `art/make_preview_v101.py`; the alternate centered-banner layout is `previews/v101_preview_B.png`.

## v1.0.0
First Workshop release. No gameplay changes from v0.9.2; saves from v0.9.x are compatible.
- New key-art Workshop preview image (`About/Preview.png`, 1280x720, built from the mod's own textures; stylized art, not a gameplay screenshot). Source: `art/make_preview_v10.py`.
- About.xml: version 1.0.0, final description note (the "pre-release" line is gone). packageId `krabshack.golf` is unchanged so existing saves keep matching the mod.
- Workshop files (not shipped in the mod folder): `workshop/description_steam.txt` (Steam BBCode) and `workshop/UPLOAD_STEPS.md`.
- Assembly version set to 1.0.0.

## v0.9.2
Fixed the golf bag rack looking upside down or on its side when rotated.
- Cause: the v0.7.1 art was one front elevation, saved as Graphic_Multi by rotating that drawing 0, 90 and 180 degrees. North was upside down; east (and the flipped west) looked like the rack was lying on its side. The def was already Graphic_Multi and rotatable, with no west texture (RimWorld mirrors east) and no separate interaction cell.
- Fix: drew a real front (south), back (north) and side (east) elevation, all right-side up, in the same style as the scoreboard and the golf club set. Clubs lean toward the front on the side views. West still uses the east texture flipped. The unsuffixed icon matches the south (front) view.
- No code or def changes. v0.9.1 saves are compatible.
- Preview: `previews/v092_rack_rotations.png` (a render of the textures, not an in-game screenshot).

## v0.9.1
Polish and bug-fix pass over the whole mod (no new features). Reviewed code, XML, saves, tick costs and text.
- Fixed: the Golf tree and Golf hedge descriptions (and the v0.7.1 changelog) said "Growing skill 3"; the game's skill is Plants (the work type is Growing). They now say "Plants skill 3 or more (Growing work)".
- Fixed: the "Challenge a visitor" button re-checked every colonist's weather comfort every frame while the scoreboard, a rack or a tee was selected. The button state is now refreshed once a second; clicking it still checks fresh.
- Fixed: Tournament History jumped to a different row when the live visitor scorecard appeared or disappeared above your selection. The selection now stays on the same row.
- Fixed: the minimum green fee (10 silver) ignored the green fee multiplier, so a very low multiplier still paid 10 silver. The minimum now scales with the multiplier.
- Fixed: visitors can only be scheduled on a player home map (not temporary or quest maps).
- Changed: clearer "why visitors can't come" wording for the Course rating window ("no numbered course hole (number a tee that has a linked cup)", "no golf bag rack for visitors to borrow clubs from").
- Changed: the golf scoreboard and golf bag rack descriptions now mention the course rating, challenges and borrowed clubs.
- Changed: American English pass ("grayed out", "gray-green"); removed an unused string in the arrival letter code.
- Checked, no change needed: the golf bag rack is rotatable (rotatable true, Graphic_Multi with north, east and south art, west is east flipped, one cell so no separate interaction cell); every Golf tab entry has an order, an icon and a description; all new saved fields have defaults, so v0.6 to v0.8 saves load; per-tick work is limited to one cheap check per map component (visitor checks run every 250 ticks, scheduling every 2,500).

## v0.9.0
Visiting golfers. Every number below is in GolfVisitors.cs and GolfCourseQuality.cs.
- New: **visiting golfers**. 1 golfer (40%), 2 (40%) or 3 (20%) from a random friendly or neutral humanlike faction (friendlier factions come more often) walk in from the map edge between 7:00 and 13:00 and play your course. They arrive fed and rested. If no such faction exists, nobody comes. Each visitor has a golf level of 5 to 16; 30% of groups bring one touring pro (level 14 to 20). They use the faction's basic member kind (villager if it has none), adults only, able to walk and swing.
- New: **when they come**. Never without at least one numbered course tee with a cup and a golf bag rack, during a thunderstorm, below 5 C or above 38 C outdoors, with danger on the map, or while a tournament is underway or postponed. At least 4 days apart, one group at a time. The average wait is `14 / (0.4 + 1.2 x rating) / frequency` days: about 35 days on a bare course and 9 on a perfect one at 1x. Visits fire as the "visiting golfers" incident (the storyteller never picks it on its own).
- New: **course rating** (0 to 100%): 30% holes (9 for full marks), 20% a clubhouse, 15% trees, shrubs and hedges within 4 cells of each hole's line (12 for full marks), 15% holes with a putting green around the cup, 20% upkeep (filth near the holes, with tracked dirt and sand counting a quarter, times the average hit points of golf buildings). 75% or more is a beautiful course. 12 or more filth points or golf buildings under 60% hit points make it messy. The scoreboard has a **Course rating** button with the full breakdown and when visitors can next come.
- New: **borrowing clubs**. Each visitor walks to the nearest reachable bag rack and borrows the best set not already lent (the set stays in the rack; its inspect pane says how many are lent). With no sets in any rack, they play their own normal set. Borrowed quality uses the v0.6 club table.
- New: **their round**. Visitors play the course in order with the same shot, tree, dogleg, wind, rain, fog and snow physics as colonists, but no carts. Holes they can't reach are skipped and shown as "-". They step off to eat or rest when very hungry or very tired, and wait out storms and tournaments (the visit clock pauses for up to half a day). Their scores never touch colony golf levels, records or the champion race. A visitor's hole in one gets its own letter, and nearby colonists cheer it.
- New: **scorecard**. While visitors play, Past tournaments shows a live scorecard at the top; when they leave it's filed with the tournaments under a teal VISITORS tag, with teal visitor rows and the hole-by-hole card. Visits never count as tournaments, titles or majors (the summary counts visits separately). The scoreboard's inspect pane shows each visitor's progress.
- New: **green fee and tips**. Each visitor pays `12 x holes played x (0.7 + 0.6 x rating)` silver. Tips: a full round at par or better adds 20% plus 10% per stroke under par (up to 60%); a beautiful course adds 25%; each hole in one adds 75 silver. Everything is scaled by the green fee multiplier. The silver is dropped by the bag rack they borrowed from. Goodwill: +2, +1 more for a great round and +1 more for a hole in one; +1 if they ran out of time (paid for holes played). A departure letter lists every score, the fee, the tips and the goodwill.
- New: **risk**. A visitor hurt (health down 5% from arrival) or downed: everyone leaves at once, no fee, goodwill -8. Very hungry or very tired for about 6 hours in total: half fee, goodwill -3. A messy course at the end of the round: 60% fee, goodwill -2. If their faction turns hostile they leave without paying. A visit ends after 15,000 ticks plus 4,000 per hole (at most 60,000, plus pauses); visitors who never got to play leave with a short note and no fee.
- New: **challenge a visitor**. On the golf scoreboard, a bag rack or a course tee while visitors are playing. Pick a visitor; your best free colonist golfer (highest golf level, not drafted, downed, very hungry or tired, or weather-blocked) walks to that visitor's current hole and plays the rest of the course. Lowest total over the holes both played wins: "beat a visiting golfer" (+8 mood, 3 days) or "lost to a visiting golfer" (-5, 2 days); a tie is halved, and no holes in common means no result. One match per visit. The challenger's round counts as normal golf (levels, records) and shows on the visit's scorecard as "(challenger)".
- New: **mod settings** (Options > Mod settings > Colony Golf): allow visiting golfers (on), visit frequency (0.25x to 4x) and green fee multiplier (0x to 3x).
- Dev tools: send visitors now, end the visit now, reset the time between visits, show the course rating.
- Changed: the scoreboard's "Last tournament" line now shows the newest tournament (it showed the oldest).
- Save compatible with v0.1 to v0.8 (new map component and saved fields all have defaults).

## v0.8.0
Weather and seasons. Every number below is in the code (GolfWeather.cs, GolfShot.cs) and the Python copy in tools/sim_golf.py.
- New: **wind**. Vanilla only tracks how hard the wind blows on a map, so the mod adds a direction per map (saved; picked once for old saves, drifts a few degrees an hour and shifts by up to 60 degrees whenever the weather changes). Strength is vanilla's own map wind speed (1.0 = 100%, capped at 2.5). A ball in the air is pushed by `strength x 1.4 cells/sec x airtime`, with airtime = (6 + 3.2 x carry) ticks, capped at 4.5 cells: a 10-cell drive drifts 0.9 cells at 100% wind and 2.2 cells in a gale; a 3-cell chip drifts 0.4; putts never leave the ground, so they don't drift at all. The ball visibly curves downwind in flight.
- New: golfers **aim off** to cancel part of the wind: 35% of the expected drift at golf level 0 up to 85% at level 20 (with misjudgement of +/-30% down to +/-10% of that), so in a 100% crosswind a level 0 golfer misses the line by about 0.6 cell, level 10 by 0.4 and level 20 by 0.1. A headwind makes them club up (up to +4% reach), a tailwind carries farther. Wind also trims hole-out chances by 1/(1 + 0.35 x strength). A shot pushed 1.3 cells or more says "Wind-blown!".
- New: **windsock** (Architect > Golf; 8 wood + 6 steel, Beauty 2). It points downwind, fills out from limp to full as the wind picks up (limp under 30%, half under 80%) and flutters. Select it for the wind speed, direction and conditions. Selecting a tee or hole draws a wind arrow beside it, and a ball in flight carries a small arrow that grows with the wind.
- New: **inspect text**. Tees, holes and the windsock list the wind (tier, direction, percent and, on a tee, "headwind", "tailwind" or "crosswind from the left" for that hole's line), rain and wet ground, fog, snow, thunderstorms and extreme temperature, each with what it does. Zoomed in with a tee selected, a colored wind label shows over it. The golf leaderboard shows the wind and this season's major status.
- New: **rain and wet ground**. Ground soaks up over about an hour of rain and dries in about 0.4 day. At full wet: fairway roll -50%, tee box -40%, green -35%, rough -70% (any rain counts as at least 60% wet). Rough shots lose another 12% reach and 15% accuracy. Putts longer than 1.5 cells lose up to 8% (full effect from 4.5 cells), and misses finish short 70% of the time instead of 50% (and leave a 25% longer putt). Wet sand packs down: bunkers are up to 25% less likely to keep you stuck.
- New: **fog** (vanilla Fog and Foggy Rain; any weather with a sight cap counts at 70%). Reach -10%, aim scatter +20%, distance scatter +10%, hole-out chance halved, and nobody can see a pin more than 26 cells away (they just hit toward it as far as they can).
- Changed: **snow**. Snow still shows on fairways and rough, and greens, tee boxes, bunkers and water hazards stay clear (v0.6.1). A ball landing on fairway or rough with 0.10 snow depth or more loses up to 55% of its roll (full effect at 0.60 deep). Tees' inspect text says how much.
- New: **thunderstorms** (vanilla Dry and Rainy Thunderstorm, and Flashstorm). Golfers don't start rounds; golfers already out stop ("Thunder! Heading in"), and the round message says why.
- New: **extreme temperatures** follow vanilla's own comfort range (GenTemperature.ComfortableTemperatureRange, so clothes count). Below 5 C outdoors only golfers whose comfortable range reaches down to the outdoor temperature will golf (about "dressed warmly"); above 38 C only golfers whose range comes within 4 degrees of it. Golfers already out get 3 degrees of slack so they don't flip-flop.
- Changed: **tournaments postpone, not cancel**. Thunderstorms postpone a tournament for as long as they last, with a message and a "back on!" message after; the clock doesn't run while it's postponed (as for danger and night) and golfers pick up at their next hole. If everyone left to play is too cold or hot, the tournament is postponed the same way. Starting one by hand is refused during a thunderstorm; the automatic start waits for a calm, comfortable morning. The scoreboard shows "Postponed: thunderstorm".
- New: **seasonal majors**. One per season: Spring Open, Summer Championship, Autumn Classic, Winter Invitational (from vanilla's local season for the map's latitude; permanent-season worlds use the four quadrums). With Automatic tournaments on, the colony holds the season's major by itself on the first calm morning (8 to 11) between days 2 and 13 of the season, with 3+ golfers, a 3+ hole course and at least 2 days since the last tournament (ignoring the regular 15-day cooldown). With it off, a letter announces it once and you hold it from a tee: **Hold a tournament** now offers "The {major}" or "An ordinary tournament". If a major is called off it can be held again. Ordinary tournaments are unchanged.
- New: **major trophy**: a gold cup with a ribbon and emblem for the season (blossom, sun, leaf, snowflake), Beauty 55 (ordinary trophy 30), market value 1,200, engraved with the major's name. The winner gets "won a golf major" (+20 mood for 12 days; an ordinary win is +12 for 6 days). Tournament History shows a seasonal MAJOR tag, the detail title says "Spring Open: Tournament #7", and the summary counts majors.
- Dev tools: start this season's major now, roll a new wind direction, soak the course. (Vanilla's dev "Change weather" tests the rest.)
- Save compatible with v0.1 to v0.7.1 (all new saved fields have defaults; wind direction is picked on first load).

## v0.7.1
- New: a **Golf** tab in the architect menu (next to Recreation). Every golf building and terrain lives there: tee, hole, cart, golf terrain (tee box, fairway, rough, putting green, bunker, water hazard), yardage marker, ball washer, scoreboard and bag rack, plus the new tree and hedge plant tools. Cancel and Deconstruct are on the tab too.
- New: **Golf tree** plants a real vanilla tree (oak, poplar, pine, birch, and every other tree in the game). Right-click the button to pick a species. A colonist with Plants skill 3 or more plants an established tree (2,000 work, scaled by Plant Work Speed), so it affects shots immediately and uses the game's own art, leafless winter graphic and snow overlay. These are landscaping jobs, not farmed saplings: golf terrain has no fertility, so a sapling would never grow up.
- Changed: **Golf hedge** now plants a vanilla bush, bramble or berry bush the same way (800 work). Low shots still have a 35% chance to be knocked down; rolling balls stop against it. Winter leafless art and snow come from the vanilla plant. The old v0.7 planter-box hedge is no longer buildable but still works in existing saves.
- New: the golf bag rack can be rotated while placing (Q and E) or later.
- New: the scoreboard and bag rack inspect panes say `Clubhouse: yes (impressiveness N, mood +X)` or explain why the room isn't a clubhouse yet. The vanilla room overlay still labels the room "clubhouse".
- Changed: the hole-in-one letter is now titled "{Name} sank a hole in one" so it isn't stacked with the floating "Hole in one!" text at the cup. The cup text, mood thought and letter body are unchanged.
- Save compatible with v0.1 to v0.7.0.

## v0.7.0
- New: trees and hedges are part of the course. A ball is low for the first 15% and the last 20% of its flight; each tree or hedge cell it passes over then can knock it down: mature trees (growth 70%+) 40%, young trees 25%, golf hedges 35%. Mature trees also catch 10% of balls mid-flight in their canopy. The first cell next to the golfer is ignored, and each obstacle cell is checked once (first hit wins). A clipped ball drops 0.3 to 1.5 cells back from the tree (up to 1 cell to the side), with a wooden knock, a leaf puff and "Clipped a tree!". Rolling balls stop against trees and hedges. Holes in one are scaled down by the tree risk on the line.
- New: golfers plan around trees. Before each full shot they compare aiming straight and up to 6, 12 or 18 degrees left or right and pick the lowest of clip risk + 1/60 per degree off line (straight wins ties, so open holes play exactly as before).
- New: dogleg holes. A tee's **Add dogleg corner** button places a corner flag (up to 2 per hole, each at least 4 cells from the tee, the hole and the other corner). Par uses the full path length (tee, corners, hole) with the usual rules (14 or less par 3, 28 or less par 4, more par 5). Golfers lay up toward the next corner without running through it; a corner counts as passed when the ball is within 5 cells of it or past it along its leg. When the corner's far side is within reach, a golfer may cut the corner: chance = 0.1 + 0.5 x golf skill - 1.5 x tree risk on the direct line, between 0% and 60% ("Cutting the corner!"). **Clear dogleg** on the tee or **Remove corner** on a flag removes them. Changing corners resets that hole's record. Fairway stripes follow each leg, and the selection line, tee, hole and corner inspect strings show the dogleg path.
- New buildings (Architect > Recreation): golf hedge (15 wood, Beauty 3, slows walking), yardage marker (6 wood, Beauty 1, shows the distance to the nearest cup when zoomed in), ball washer (20 steel, Beauty 3), golf scoreboard (2x1, 50 wood + 20 steel, Beauty 4; colonists read it for golf recreation; leaderboard, live scoreboard and past tournaments buttons; inspect pane shows the champion and the last tournament), golf bag rack (40 wood, Beauty 2, stores up to 3 golf club sets).
- New: clubhouse room. A room with a golf scoreboard or golf bag rack is a clubhouse (score 35 per scoreboard or rack, +10 per golf trophy, +4 per other recreation building; never outdoors). Trophies alone don't change a room's role, so a dining room or rec room that already shows off a trophy stays what it is. Golfers who played golf in the last day (any hole or full round) get "relaxing at the clubhouse" while there: +2 (impressiveness under 30), +4 (30 to 64) or +6 (65 and up).
- Changed: Tournament History standings show a real scorecard instead of the "1-2-3-4" Holes column: one narrow column per hole numbered 1 to N, a Par row on top, and each cell's strokes color-coded vs par (eagle or better gold, birdie green, par plain, bogey light red, double bogey or worse red, aces boxed in gold) with a per-hole tooltip. A legend sits above the table. Status is shortened to Done, DNF or DNS (hover for why). The window is a bit wider; if a card ever doesn't fit, it scrolls sideways.
- New CC0 sound: tree hit. All art drawn by the mod author (CC0).
- Save compatible with v0.1 to v0.6.1.

## v0.6.1
- New: Tournament History window, opened from **Past tournaments** on the golf leaderboard or the live scoreboard. The left side lists every past tournament on the map (newest first) with the date, winner, winning score, field size and course length. Click one to see its full final standings on the right (place, golfer, total, vs par, per-hole scores, winner highlight; deceased golfers are grayed out). A summary at the top shows the total, who has the most titles, and the best winning score. History is no longer capped at 10 tournaments. Saves from v0.6 and earlier still load: they show the old one-line results ("standings not recorded") until new tournaments are held, which store full standings going forward.
- Fixed: several golf carts can be in use at once. Before, a golfer only looked for a cart once, at the start of the round, and only within 20 cells of the first tee, and gave up if that one cart was already reserved (common with tournament pairs). Golfers now use any free cart within 40 cells of any course tee, try the next nearest if a reservation fails, and can pick up a cart that frees up near a later tee. Still one golfer per cart. A parked cart's inspect pane says if it's too far from the course, forbidden, or waiting for a 2-hole course.
- Fixed: only the colony's own people take casual golf jobs. Visitors, traders, quest lodgers and prisoners are excluded. Colony slaves may still play in their recreation time. Tournaments stay limited to free colonists, as before.
- Fixed: in winter, snow no longer buries water hazards, bunkers, putting greens or tee boxes (`holdSnowOrSand` is false on those). Fairways and rough still hold snow, so the course keeps a winter look and can be cleared by hand with vanilla snow-clearing. Snow already sitting on the cleared surfaces from an older save is removed when the map loads.
- Save compatible with v0.1 to v0.6.0.


## v0.6.0
- New: golf club sets. Make one at a crafting spot, fueled smithy or electric smithy (40 wood or any metal, 9,000 work, Crafting 3, no research). The set is worn in its own "golf bag" apparel slot (waist), so it never conflicts with belts, packs, shields or other mods' utility items, and colonists put one on by themselves.
  - Quality changes every golf shot, compared to a normal set: distance from -4% (awful) to +12% (legendary), aim and distance scatter from +8% to -20%, and putting from -4% to +10%. Colonists without a set play with improvised clubs (-5% distance, +10% scatter, -5% putting).
  - The info card shows Golf distance, Golf aim scatter and Golf putting. The leaderboard has a new Clubs column with a tooltip.
  - Golfing with masterwork clubs gives "golfed with masterwork clubs" (+2 mood, 1 day); legendary gives +4.
- New: golf cart (Architect > Recreation; 70 steel, 2 components, 4,000 work, Construction 4, no research or power). A colonist starting a course round of 2+ holes within 20 cells of a free cart rides it for the round: "riding a golf cart" gives +60% move speed. The cart is drawn under the golfer while driving and parked beside them for shots, and its spot shows an empty bay until the round ends. One golfer per cart. Includes a new CC0 cart sound.
- Save compatible with v0.1 to v0.5.2. Existing colonists start with improvised clubs, so scores get slightly worse until they have sets.

## v0.5.2
- Changed: tournament golfers go out in pairs (2 on the course at a time) instead of groups of 3, so a full field of 8 plays as 4 even pairs. With an odd field, the last golfer out plays solo, and the start letter says so. Golfers who are furthest behind still go out first. Casual golf is unchanged (up to 3 per tee).
- Much more varied trash talk, with no repeats in a row:
  - Champion takeover lines: 35 general, plus 8 extra-savage lines for Abrasive colonists and 6 gracious lines for Kind colonists. Some lines quote both golfers' recent form.
  - Tournament clubhouse lead changes: 30 general, plus 5 Abrasive and 4 Kind lines. Some quote both scores.
  - Rivalry announcements: 26 lines.
  - Each message type skips the last 10 lines it used.
  - Social log: golf banter and golf trash talk each have 34 sentence templates with swappable phrases (hundreds of combinations). About a third of banter and half of trash talk add a bonus sentence based on the speaker's traits (Abrasive or Kind), better or worse recent form than the other golfer, rivalry, or the champion title (12 new sentence packs). The lines are generated by tools/make_golf_talk.py.
- Save compatible with v0.1 to v0.5.1.

## v0.5.1
- Changed: the Colony Champion and leaderboard order now reward how well a golfer plays, not how much. Before, golfers were ranked by golf level, then XP, then average, so the colonist who had played the most holes usually came out on top.
  - New ranking: golfers with at least 9 holes come first (only they can be champion; before, it was 3), then the lowest **Form** (average score per hole over the last 18 holes), then the higher golf level, then the better lifetime average.
  - Each golfer's last 18 hole results are now saved. Saves from v0.5.0 and earlier have no hole-by-hole history, so holes without history count at the golfer's older lifetime average until 18 new holes replace them. The ranking switches over right away on load.
  - Leaderboard: new **Form** column (hover a golfer's Form to see the lifetime average), the **Avg** column is now labeled as lifetime, unqualified golfers show "-" for rank (with a tooltip), and the champion crown's tooltip explains how the champion is picked. The status line on tees shows the champion's form.
  - Tournament fields are seeded by the same ranking (the letter now lists each golfer's form). Rivalries pair the top two by the same ranking (10+ holes each) when their forms are within 1 stroke per hole of each other (before, it was within 3 golf levels).
- Save compatible with v0.1 to v0.5.0.

## v0.5.0
- New: golf tournaments. Start one with **Hold a tournament** on any numbered course tee or on the leaderboard (with a confirmation), or leave **Automatic tournaments** on and the colony will sometimes organize one by itself on a calm morning (needs 3+ course holes and 3+ golfers, at most once every 15 days, about once every 10 days after that).
  - Up to 8 colonists (highest golf level first) each play one full round of stroke play. Golfers are sent out in groups of up to 3, whoever is furthest behind first, and leave casual work to play. They are never pulled from sleep, meals, surgery, rescues, firefighting, caravan packing, rituals or player-forced jobs.
  - Interruptions are handled: drafted, downed, mental break, very hungry or very tired golfers step off and pick up at their next hole later (a hole cut off midway is replayed). Play pauses while the colony is in danger (golfers are called off the course) and at night (21:00 to 06:00); paused time doesn't count against the 2-day limit. If the course layout changes, the tournament is called off.
  - Live, non-blocking scoreboard (position with ties, thru, to par, strokes, status) with a time-left line and a Call off button.
  - Results letter with full standings (DNF and why) and rivalry bragging rights. Every finished tournament round also counts as a normal full round for best rounds and course records.
  - The winner gets an engraved golf trophy (packed up, install anywhere; Beauty 30) and "won the golf tournament" (+12, 6 days). Other players get +4 (3 days); colonists watching nearby get +3 (1 day). The last-place finisher (3+ finishers) gets a small hit.
  - Leaderboard: tournament button, Automatic tournaments toggle, Past tournaments list, a Titles column, and a rivalry line.
  - The course is closed to casual rounds during a tournament (practice tees stay open for non-players).
- New: golf personalities.
  - Hole in one: colonists who see it (within 14 cells, line of sight, awake) cheer with floating text, get "saw a hole in one" (+4 mood) and +6 opinion of the golfer. The letter says how many saw it.
  - Bad rounds (about +1 per hole or worse): "rough golf round" (-3), or "sore loser" (-6) for Abrasive or Volatile colonists.
  - Champion title changes: the dethroned champion gets -3 mood (-6 if a sore loser) and -4 opinion of the new champion, and the new champion's trash talk shows in the message (at most every 2 days).
  - Rivalry: the top two living golfers (10+ holes each, within 3 golf levels) become rivals, announced with a message. Rivals get -2 opinion of each other (-10 "bitter golf rival" for sore losers), trash talk each other on the course, and keep a tournament head-to-head record. A rivalry lasts at least 5 days unless one of them dies or leaves.
  - New social interactions while golfing together: golf banter (+2 opinion, stacks) and golf trash talk (-2 opinion for the target), with new speech icons and log text.
- New: one **DEV: Golf tools** button on tees in Development mode (replaces the god-mode-only Golf Enthusiast button): start a tournament now, finish it now, reset the automatic tournament cooldown, force the next tee shot to be a hole in one, make two colonists rivals, give Golf Enthusiast.
- Save compatible with v0.1 to v0.4.

## v0.4.0
- Tee markers rotate: use the rotate keys (Q and E) while placing a tee, or the new "Rotate markers" button afterward.
- Redrawn golf terrain at vanilla resolution (1024 px per 16 x 16 cells, 64 px per cell; v0.3 was half that, which looked blurry). Painterly, slightly desaturated, and clearly different from each other: manicured tee box in neat cut squares, mid-green fairway with wide mowing stripes, dark shaggy tufted rough, bright smooth putting green, raked bunker sand, and muted pond water. Edges and draw order retuned so neighboring surfaces read cleanly.
- Fairway stripes follow each hole: fairway now has four stripe variants (north-south, east-west, and two diagonals). Players still paint plain "fairway"; the mod swaps each fairway cell to the variant matching the nearest tee-to-hole line (within 40 cells), and fairway far from any hole keeps north-south stripes. Restriping happens right away when a tee is built, removed or relinked, and otherwise sweeps the map about every 20 seconds.
- Leaderboard: dead golfers stay listed, grayed out, with "Deceased" under Hands / Eyes; they can't hold or win Colony Champion, and a champion who dies loses the title right away (with a message if nobody can take it). Golfers who left the colony show "Away".
- Leaderboard: the course header now says "No full rounds on this layout yet (the course changed since the last one)" when the course record belongs to an older layout, and a best round set on an earlier layout is marked with * (with a tooltip). Only full rounds count as rounds and best rounds, as before.
- Leaderboard: Hands / Eyes shows "(downed)" when relevant and has a tooltip (including when low Consciousness is what's dropping Manipulation).
- Colonists with under 20% Manipulation can't start golf and stop between holes ("too injured to swing a club"). Above that, low Manipulation still costs distance and putting.
- Hole apron color matches the new putting green.
- Save compatible with v0.1 to v0.3.

## v0.3.0
- Fixed: colonists quit the course after hole 1. A round used to end as soon as recreation was full (one hole usually fills it in Recreation time), or when merely Hungry, and the reason only showed as a 3-second floating text. Now rounds continue during Recreation time; in Anything time a colonist plays at least 3 holes before stopping for full recreation; they stop only when very hungry, very tired, or when the schedule leaves recreation time; and every early stop posts a message with the reason and holes played ("Steve stopped golfing after 2 of 6 holes: very hungry."). A hole in progress is always finished even if the schedule changes.
- Fixed: no sound when the ball dropped in the cup (vanilla Tick_High is a UI sound). New bundled CC0 sounds: drive, putt, cup drop, water splash, and sand thud.
- New: modular course terrain in Architect > Floors > golf terrain: tee box, fairway, rough, putting green, bunker sand, and water hazard.
- New: shot-by-shot simulation from the ball's real lie. Fairway rolls out, rough is short and wild, bunkers don't roll and sometimes keep the ball, water costs a penalty stroke plus a drop, greens make putts easier and longer, painted tee boxes give a slightly better drive. Plain ground still works. A golfer picks up at par + 5. Par is still set by distance.
- New: golf performance uses Manipulation (distance, putting) and Sight (aim). Shown on the leaderboard.
- New: Golf Enthusiast trait (rare): +50% golf XP, +40% recreation from golf, and picks golf about twice as often. Dev mode adds a tee button to give it for testing.
- New: Colony Champion: the best golfer (once 2+ colonists have played 3+ holes) gets a +5 mood thought, a crown on the leaderboard, and a message when the title changes.
- New: leaderboard records line (most aces, best average, best round ever) and a Hands / Eyes column.
- New: redrawn tee and hole art, 4 tee marker colors, 4 flag colors plus a cup-only option, new icons, and a putting-green coverage line on the hole.
- Ball visuals: flies to where it lands, then rolls out; sinks into the cup; bunker puffs; water splashes. Result text for bunkers, water, and pick-ups.
- Save compatible with v0.1 and v0.2.

## v0.2.0
- Courses: number up to 9 tees ("Course hole" gizmo with swap-on-conflict, or auto-number from a tee). Colonists play the course in order as one round; unnumbered tees remain practice holes.
- Rounds stop early between holes if recreation is full, the colonist is hungry or very tired, or it's work or sleep time. Only full rounds count as rounds.
- Round total vs par, per-colonist rounds and best round, course record (resets if the layout changes), and a round mood thought.
- Visible ball: arcs with a ground shadow, rolling putts, and a drop into the cup with a result mote (Hole in one!, Eagle!, Birdie!, Par, Bogey, Double bogey+). Swing lunge, a ball-click sound (vanilla PlayBilliards), and a cup "plink" (vanilla Tick_High).
- Leaderboard is now a table window (Level, XP, Holes, Avg, Best hole, Rounds, Best round, Aces), with a course summary and the leader highlighted in gold.
- Map labels for course hole numbers, and course route lines when a course tee or hole is selected.
- Polish: removed the "Stroke N" text spam, the tee sprite no longer has a painted ball (the real ball is drawn), a shorter address time for putts, up to 3 golfers can share a tee, and the hole-in-one letter is timed to the ball dropping.
- Save compatible with v0.1 (the old "rounds" stat is now shown as Holes).

## v0.1.0
- First version: tee, hole, golf recreation, golf levels, hole records, leaderboard.
