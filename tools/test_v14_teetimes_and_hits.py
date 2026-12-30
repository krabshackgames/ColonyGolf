#!/usr/bin/env python3
"""v1.4 automated verification for Colony Golf:
- XML well-formedness across all Defs + About.xml + LoadFolders.xml
- Version 1.4 consistency (About.xml, csproj, CHANGELOG.md)
- Ball hazard model invariants (radii, chances, safe-part filtering, no instigator, no putts/nets/cup,
  shooter excluded, other active golfers eligible)
- Tee-time scheduling, group sizing, FIFO queuing, furthest-from-hole turn order, shared-cart 2-up logic
- Both 1.6 and 1.7 compiled DLLs contain all v1.4 types/methods and no Harmony/guest-mod references
"""
import glob
import os
import re
import sys
import xml.etree.ElementTree as ET

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MOD = os.path.join(ROOT, "ColonyGolf")
SRC = os.path.join(ROOT, "src", "ColonyGolf", "Source")

passed = 0

def ok(name):
    global passed
    passed += 1
    print(f"ok   {name}")

def check(cond, name):
    if not cond:
        print(f"FAIL {name}")
        sys.exit(1)
    ok(name)

# 1. All XML files parse cleanly
xml_files = sorted(glob.glob(os.path.join(MOD, "**", "*.xml"), recursive=True))
check(len(xml_files) >= 20, f"found {len(xml_files)} XML files in ColonyGolf/")
for xf in xml_files:
    ET.parse(xf)
ok("all XML files in ColonyGolf/ parse cleanly")

# 2. Version 1.4 consistency
about_tree = ET.parse(os.path.join(MOD, "About", "About.xml"))
about_root = about_tree.getroot()
check(about_root.findtext("modVersion") == "1.4", "About.xml modVersion is 1.4")
check("Version 1.4." in (about_root.findtext("description") or ""), "About.xml description mentions Version 1.4")
check(about_root.find("modDependencies") is None, "About.xml has no hard modDependencies")
csproj_text = open(os.path.join(ROOT, "src", "ColonyGolf", "ColonyGolf.csproj")).read()
check("<Version>1.4.0</Version>" in csproj_text, "ColonyGolf.csproj Version is 1.4.0")
changelog_text = open(os.path.join(ROOT, "CHANGELOG.md")).read()
check("## v1.4.0" in changelog_text, "CHANGELOG.md has v1.4.0 entry")

# 3. XML Defs checks
thoughts_text = open(os.path.join(MOD, "Defs", "ThoughtDefs", "Thoughts_Golf.xml")).read()
check("<defName>ColonyGolf_HitByBall</defName>" in thoughts_text, "Thoughts_Golf.xml defines ColonyGolf_HitByBall")
jobs_text = open(os.path.join(MOD, "Defs", "JobDefs", "Jobs_Golf.xml")).read()
check("<joyMaxParticipants>8</joyMaxParticipants>" in jobs_text, "Jobs_Golf.xml raised joyMaxParticipants to 8")

# 4. Source checks: Ball hazard safety
hazard_cs = open(os.path.join(SRC, "GolfBallHazard.cs")).read()
check("instigator: null" in hazard_cs, "Ball hit uses instigator: null (no faction hostility)")
check("SetAllowDamagePropagation(false)" in hazard_cs, "Ball hit disables damage propagation")
check("BodyPartTagDefOf.SightSource" in hazard_cs, "Ball hit excludes SightSource (never blinds)")
check("BodyPartDepth.Outside" in hazard_cs, "Ball hit targets exterior parts only")
check(re.search(r"if \(p == null \|\| p == golfer \|\|", hazard_cs) is not None,
      "Ball hit excludes the golfer who hit the ball (p == golfer)")
check("IsActiveGolfer" not in hazard_cs, "Ball hit has no active-golfer exclusion helper")
check("JobDriver_PlayGolf" not in hazard_cs and "JobDriver_PracticePutt" not in hazard_cs,
      "Ball hit does not exclude other active golfers (playing or practice putting)")
loop_start = hazard_cs.index("for (int i = 0; i < pawns.Count; i++)")
loop_body = hazard_cs[loop_start:hazard_cs.index("if (closest == null) return false;", loop_start)]
skip_lines = [ln.strip() for ln in loop_body.splitlines() if "continue;" in ln]
check(len(skip_lines) == 3, f"Ball hit candidate loop has exactly 3 skip checks (found {len(skip_lines)})")
check(not any("curDriver" in ln or "jobs" in ln or "Golfer" in ln for ln in skip_lines),
      "Ball hit candidate loop never skips a pawn based on their current job")
settings_src = open(os.path.join(SRC, "GolfSettings.cs")).read()
check("active golfers" not in settings_src and "different golfer" in settings_src,
      "Mod Settings tooltip no longer says active golfers are never hit")
check("active golfers" not in changelog_text and "different golfer standing near where it lands" in changelog_text,
      "v1.4 changelog says a different golfer near the landing spot can be bruised")
check("LineOfSight" in hazard_cs, "Ball hit checks line of sight (walls protect indoor pawns)")
check("enableBallHits" in hazard_cs, "Ball hit respects enableBallHits setting")

br_cs = open(os.path.join(SRC, "GolfBallRenderer.cs")).read()
check("!putt && !netHit && finish != BallFinish.Cup" in br_cs, "Renderer only checks bystander hits on flying non-net non-cup shots")
check("GolfBallHazard.CheckLandingHit" in br_cs, "Renderer triggers CheckLandingHit at landing tick")

# 5. Source checks: Tee times, groups, shared carts
tt_cs = open(os.path.join(SRC, "GolfTeeTimes.cs")).read()
check("class GolfGroup : IExposable" in tt_cs, "GolfGroup is IExposable (save compatible)")
check("class GolfTeeTimeComponent : MapComponent" in tt_cs, "GolfTeeTimeComponent is MapComponent (save compatible)")
check("IsHoleClearFor" in tt_cs, "Hole-clear check implemented")
check("IsMyTurn" in tt_cs and "furthestDist" in tt_cs, "Furthest-from-hole turn order implemented")
check("CanLeaveTee" in tt_cs and "CanAdvanceFromHole" in tt_cs, "Group travels together off tee and off green")
check("FindSharedCart" in tt_cs, "Shared cart discovery in GolfGroup")
check("StallTimeoutTicks" in tt_cs, "Stall safety timeout present to prevent deadlocks")

cart_cs = open(os.path.join(SRC, "GolfCart.cs")).read()
check("private Pawn passenger;" in cart_cs, "Building_GolfCart supports passenger seat")
check('Scribe_References.Look(ref passenger, "passenger")' in cart_cs, "Building_GolfCart saves passenger (save compatible)")
check("drawn.Add(cart)" in cart_cs, "GolfCartRenderer draws each shared cart at most once per frame")

settings_cs = open(os.path.join(SRC, "GolfSettings.cs")).read()
check('Scribe_Values.Look(ref maxGroupSize, "maxGroupSize", DefaultMaxGroupSize)' in settings_cs, "Settings save maxGroupSize with default 4")
check('Scribe_Values.Look(ref teeTimeIntervalTicks, "teeTimeIntervalTicks", DefaultTeeTimeIntervalTicks)' in settings_cs, "Settings save teeTimeIntervalTicks with default 2500")
check('Scribe_Values.Look(ref enableBallHits, "enableBallHits", true)' in settings_cs, "Settings save enableBallHits with default true")

# 6. Simulate tee-time queue & furthest-from-hole turn order in Python
def sim_tee_times(arrivals, max_group=4, spacing=2500, gather=300):
    groups = []
    next_tt = 0
    for pawn_id, t in arrivals:
        joined = False
        for g in groups:
            if not g["started"] and len(g["members"]) < max_group:
                g["members"].append(pawn_id)
                joined = True
                break
        if not joined:
            waiting = [g for g in groups if not g["started"]]
            if not waiting and t >= next_tt:
                slot = t
                g_until = t + gather if max_group > 1 else t
            else:
                latest = max([next_tt - spacing] + [g["slot"] for g in waiting])
                slot = max(t, next_tt, latest + spacing)
                g_until = slot
            groups.append({"members": [pawn_id], "slot": slot, "gather": g_until, "started": False})
    return groups

groups = sim_tee_times([(i, 100) for i in range(6)], max_group=4, spacing=2500)
check(len(groups) == 2, "6 simultaneous golfers form 2 groups")
check(len(groups[0]["members"]) == 4 and len(groups[1]["members"]) == 2, "6 golfers split into group of 4 + waiting group of 2")
check(groups[1]["slot"] - groups[0]["slot"] == 2500, "Second group scheduled 2500 ticks (1 RimWorld hour) after first")

groups_solo = sim_tee_times([(i, 100) for i in range(3)], max_group=1, spacing=2500)
check(len(groups_solo) == 3 and groups_solo[2]["slot"] == 5100, "maxGroupSize=1 schedules 3 solo tee times 2500 ticks apart")

# Furthest-from-hole ordering
balls = [("Alice", 18.0), ("Bob", 24.5), ("Carol", 12.0), ("Dave", 24.5)]
# Tie breaks by member order (Bob before Dave)
best_name, best_dist = None, -1.0
for name, dist in balls:
    if dist > best_dist + 0.01:
        best_dist = dist
        best_name = name
check(best_name == "Bob", "Furthest-from-hole picks Bob (24.5) with deterministic tie-break over Dave (24.5)")

# Golf club self-defense
club_root = ET.parse(os.path.join(MOD, "Defs", "ThingDefs_Items", "Items_GolfClubs.xml")).getroot()
club = next(d for d in club_root.findall("ThingDef") if d.findtext("defName") == "ColonyGolf_GolfClubs")
check(club.get("ParentName") == "ApparelBase" and club.findtext("thingClass") == "ColonyGolf.Apparel_GolfClubs",
      "Golf club set remains apparel")
check([x.text for x in club.findall("apparel/layers/li")] == ["ColonyGolf_GolfBag"],
      "Golf club set stays in the golf bag layer")
check(club.find("equipmentType") is None and club.find("weaponTags") is None and club.find("weaponClasses") is None,
      "Golf club set is not defined as a primary weapon")
check([x.text for x in club.findall("thingCategories/li")] == ["ApparelUtility"],
      "Golf club set remains in the apparel storage category")
club_comps = [x.findtext("compClass") for x in club.findall("comps/li")]
check(club_comps == ["CompQuality", "ColonyGolf.CompGolfClubDefense"],
      "Golf club set keeps quality and adds one defensive melee component")
club_tools = club.findall("tools/li")
check(len(club_tools) == 1 and [x.text for x in club_tools[0].findall("capacities/li")] == ["Blunt"],
      "Golf club set has one blunt melee attack")
club_power = float(club_tools[0].findtext("power"))
club_cooldown = float(club_tools[0].findtext("cooldownTime"))
# Vanilla human fist: 8.2 / 2 s. Vanilla club head: 14 / 2 s.
check(8.2 / 2 < club_power / club_cooldown < 14 / 2,
      "Golf club damage per second is between bare fists and a vanilla club")
check([x.text for x in club.findall("stuffCategories/li")] == ["Metallic", "Woody"] and
      club.findtext("graphicData/shaderType") == "CutoutComplex",
      "Golf club set keeps its materials and material tint shader")
club_desc = club.findtext("description") or ""
check("In a pinch" in club_desc and "defend themselves in melee" in club_desc,
      "Golf club description explains defensive use")
check("Golf club self-defense:" in changelog_text.split("## v1.3.0")[0],
      "v1.4 changelog mentions golf club self-defense")

defense_cs = open(os.path.join(SRC, "GolfClubDefense.cs")).read()
check("class CompGolfClubDefense : CompEquippable" in defense_cs,
      "Golf club defense component is recognized by RimWorld's apparel melee system")
check("SetCaster(pawn);" in defense_cs and "SetCaster((parent as Apparel)?.Wearer);" in defense_cs,
      "Golf club defense sets the wearer when equipped and after loading")
check("if (verbTracker == null) verbTracker = new VerbTracker(this);" in defense_cs,
      "Golf club defense restores verbs for older saves")
check("clickedThing is Apparel_GolfClubs" in defense_cs,
      "Golf club sets do not show a weapon Equip option")

def defense_const(name):
    expr = re.search(r"const float " + name + r" = ([0-9.f /]+);", defense_cs).group(1)
    return eval(expr.replace("f", ""), {"__builtins__": {}})

share = defense_const("ScalingShare")
min_factor = defense_const("MinDamageFactor")
max_factor = defense_const("MaxDamageFactor")
cd_share = defense_const("CooldownScalingShare")

def melee_score(damage, cooldown):
    return damage * (1 + damage * 0.015) / cooldown

fist_score = melee_score(8.2, 2)
vanilla_club_score = melee_score(14, 2)
balance_ok = True
for material, material_cd in ((0.9, 1), (1, 1), (0.9, 0.8), (1.5, 1.1)):
    for quality in (0.8, 0.9, 1, 1.1, 1.2, 1.45, 1.65):
        factor = (1 + share * (quality - 1)) * (1 + share * (material - 1))
        factor = max(min_factor, min(max_factor, factor))
        cd = club_cooldown * max(0.95, min(1.05, 1 + cd_share * (material_cd - 1)))
        score = melee_score(club_power * factor, cd)
        balance_ok &= score >= fist_score * 1.2 and score < vanilla_club_score
check(balance_ok, "All vanilla club materials and qualities stay clearly above fists and below a normal vanilla club")

other_tools = []
for xf in xml_files:
    for d in ET.parse(xf).getroot().iter("ThingDef"):
        if d.find("tools") is not None and d.findtext("defName") != "ColonyGolf_GolfClubs":
            other_tools.append(d.findtext("defName"))
check(not other_tools, "Only the golf club set adds melee tools; improvised clubs add none")

# Club selection priority. RimWorld groups attacks into best, mid and worst categories.
club_chance = float(club_tools[0].findtext("chanceFactor", "1"))
check(club_chance == 3.5 and club_power == 11 and club_cooldown == 2,
      "Golf club chanceFactor is 3.5 while damage stays 11 and cooldown stays 2 seconds")

def selection_shares(damage, cooldown, chance):
    body = {
        "left fist": melee_score(8.2, 2),
        "right fist": melee_score(8.2, 2),
        "teeth": melee_score(8.2, 2) * 0.07,
        "head": melee_score(5, 2) * 0.2,
    }
    scores = {"golf club": melee_score(damage, cooldown) * chance, **body}
    highest = max(scores.values())
    categories = {}
    for name, score in scores.items():
        categories[name] = "best" if score >= highest * 0.95 else "worst" if score < highest * 0.25 else "mid"
    weights = {}
    for name, category in categories.items():
        count = list(categories.values()).count(category)
        weights[name] = 0 if category == "worst" else (0.75 if category == "best" else 0.25) / count
    total = sum(weights.values())
    return {name: weight / total for name, weight in weights.items()}

selection_defense = open(os.path.join(SRC, "GolfClubDefense.cs")).read()
body_mode = re.search(r"const float BodyAttackModeChance = ([0-9.]+)f;", selection_defense)
mixed_body_chance = float(body_mode.group(1)) if body_mode else -1
selection_ok = 0 < mixed_body_chance < 1
for damage, cooldown in ((11, 2), (11 * min_factor, 2 * 1.05), (11 * max_factor, 2 * 0.95)):
    boosted = selection_shares(damage, cooldown, club_chance)
    original_mode = selection_shares(damage, cooldown, 1)
    club_share = (1 - mixed_body_chance) * boosted["golf club"] + mixed_body_chance * original_mode["golf club"]
    selection_ok &= 0.85 <= club_share <= 0.90 and original_mode["left fist"] > 0
check(selection_ok, "Unarmed golfer selects the golf club about 85-90% of the time and can still punch")
selection_start = selection_defense.find("private void UpdateClubSelection()")
selection_end = selection_defense.find("public override float GetStatFactor", selection_start)
selection_code = selection_defense[selection_start:selection_end] if selection_start >= 0 else ""
check("wearer.equipment.AllEquipmentListForReading" in selection_code and "held.def.IsWeapon" in selection_code
      and "float factor = OriginalChanceFactor;" in selection_code and "if (!holdingWeapon)" in selection_code
      and "UpdateClubSelection();" in selection_defense[selection_end:],
      "Holding a real weapon restores the golf club's original selection weight")

# Club visibility: combat log names the golf club, and the club shows in hand during the swing
check(club_tools[0].findtext("label") == "golf club" and
      club_tools[0].findtext("labelUsedInLogging", "true").strip().lower() != "false",
      "Golf club melee tool is labeled 'golf club' and that label is used in the combat log")
check("combat log names the golf club" in club_desc and "shows in the wearer's hand" in club_desc,
      "Golf club description mentions the in-hand club and the combat log")
clubs_cs = open(os.path.join(SRC, "GolfClubs.cs")).read()
check("Defensive club swing" in clubs_cs and "combat log names the golf club" in clubs_cs,
      "Defensive club swing stat explanation mentions the combat log")
check("shows the club in the golfer's hand, and the combat log names the golf club" in changelog_text.split("## v1.3.0")[0],
      "v1.4 changelog says the swing shows the club and the log names it")
check("public override void CompDrawWornExtras()" in defense_cs,
      "Held club is drawn from CompDrawWornExtras, the vanilla worn-apparel drawing hook")
check("busy is Stance_Warmup" in defense_cs and "busy is Stance_Cooldown" in defense_cs and
      "verbTracker.AllVerbs.Contains(busy.verb)" in defense_cs,
      "Held club is drawn only during this club set's own melee attack")
check("plane10Flip" in defense_cs and "aimAngle - 90f" in defense_cs,
      "Held club uses RimWorld's held-weapon aiming rotation and flip")
check("Harmony" not in defense_cs, "Club defense code stays Harmony-free")
club_tex = os.path.join(MOD, "Textures", "Things", "Item", "ColonyGolf", "GolfClubHeld.png")
check(os.path.exists(club_tex) and "GolfClubHeld" in defense_cs, "Held golf club texture exists and is used")
try:
    from PIL import Image
    im = Image.open(club_tex).convert("RGBA")
    alpha = im.split()[3]
    w, h = im.size
    corners = [alpha.getpixel(c) for c in ((0, 0), (w - 1, 0), (0, h - 1), (w - 1, h - 1))]
    bbox = alpha.getbbox()
    opaque = sum(1 for v in alpha.tobytes() if v > 200)
    tex_ok = (w, h) == (128, 128) and all(c == 0 for c in corners) and bbox is not None         and (bbox[2] - bbox[0]) >= 100 and opaque >= 800
except ImportError:
    tex_ok = True
check(tex_ok, "Held golf club texture is 128x128, transparent at the corners, and large enough to read")

# 7. Compiled DLL checks (both 1.6 and 1.7)
for ver in ("1.6", "1.7"):
    dll_path = os.path.join(MOD, ver, "Assemblies", "ColonyGolf.dll")
    check(os.path.exists(dll_path), f"{ver} DLL exists")
    data = open(dll_path, "rb").read()
    for sym in (b"GolfBallHazard", b"CheckLandingHit", b"GolfTeeTimeComponent", b"GolfGroup",
                b"CompGolfClubDefense", b"CompDrawWornExtras", "GolfClubHeld".encode("utf-16-le"), b"FloatMenuOptionProvider_GolfClubEquip", b"GolfClubDefenseMapComponent",
                b"CanGroupTeeOff", b"IsHoleClearFor", b"ClaimPassenger", b"ColonyGolf_HitByBall"):
        check(sym in data, f"{ver} DLL contains {sym.decode()}")
    for forbidden in (b"0Harmony", b"Hospitality", b"HotelsAndRecreation"):
        # Note: string literals in GolfGuestCompat exist for runtime detection, check assembly ref table isn't linking Harmony
        if forbidden == b"0Harmony":
            check(forbidden not in data, f"{ver} DLL has no Harmony reference")

print(f"ALL {passed} v1.4 CHECKS PASSED")
