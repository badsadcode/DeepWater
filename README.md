# DEEP WATER

*Life aboard a container ship.* A first-person maritime sandbox by **Bad Ideas Works**.

> At 03:47, the wipers are losing their fight with the Atlantic. You check the radar, set the bridge
> lights low and head down for coffee.

Design brief: [`docs/DESIGN.md`](docs/DESIGN.md) · How it's built: [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) ·
Where the crew and the cat come from: [`docs/ASSETS.md`](docs/ASSETS.md)

| 15:30, from the starboard bridge wing | 03:47, same spot |
|---|---|
| ![Day](docs/screens/wing_day.webp) | ![Night](docs/screens/wing_night.webp) |
| **The starboard walkway** | **Haddock, contributing nothing** |
| ![Deck](docs/screens/deck_day.webp) | ![Haddock](docs/screens/haddock.webp) |

| **The bridge: five real instrument screens** | **Leaning in to read the radar (E)** |
|---|---|
| ![Bridge](docs/screens/bridge_screens.webp) | ![Radar](docs/screens/radar.webp) |
| **03:47, night palette** | **"Chunky" picture mode (F7): corrugated, dithered, proud of it** |
| ![Bridge at night](docs/screens/bridge_night.webp) | ![Chunky deck](docs/screens/deck_chunky.webp) |

| **Gale 8 from the wing: whitecaps, overcast, rain** | **Rain on the walkway, deck going dark with wet** |
|---|---|
| ![Gale](docs/screens/wx_gale.webp) | ![Rain on deck](docs/screens/wx_rain_deck.webp) |
| **Fog: the world ends at the glass** | **Rain clutter on the radar** |
| ![Fog](docs/screens/wx_fog_bridge.webp) | ![Radar rain](docs/screens/wx_radar_rain.webp) |

| **A gale slam, seen from the bridge wing** | **The same slam from the foredeck** |
|---|---|
| ![Spray from the wing](docs/screens/spray_wing.webp) | ![Spray from the foredeck](docs/screens/spray_fore.webp) |
| **Rain, wipers off** | **Wipers on slow (the top fringe is out of the blade's reach)** |
| ![Wipers off](docs/screens/wipers_off.webp) | ![Wipers slow](docs/screens/wipers_slow.webp) |

| **Green water: a storm sea coming over the forecastle** | **…and piling up against the breakwater** |
|---|---|
| ![Green water over the bow](docs/screens/green_bow.webp) | ![Green water at the breakwater](docs/screens/green_breakwater.webp) |
| **Push on through it and the lashings go: a stack from bay 01 over the side** | **…and half a minute later, adrift astern of the bridge** |
| ![Containers going over the side](docs/screens/lost_fore.webp) | ![Lost containers adrift](docs/screens/lost_drift.webp) |
| **Rain on deck: puddles along the walkway, drops splashing** | **…and on the bridge wing** |
| ![Puddles on the walkway](docs/screens/rain_puddles.webp) | ![Puddles on the bridge wing](docs/screens/rain_wing.webp) |
| **Parametric roll: 28° from the bridge, alarm up** | **The roll monitor: roll period twice the GM swing** |
| ![Parametric roll from the bridge](docs/screens/roll_bridge.webp) | ![The LOAD / STAB screen in a parametric roll](docs/screens/roll_load.webp) |

*(Greybox. Rendered headless with Godot's software OpenGL fallback; the real renderer looks better.)*

## What's here (first playable)

You start on the bridge at 03:47 on 9 March, in the Western Approaches, in the rain, on autopilot for New York,
with 2,500-odd boxes on deck, a crew of five and **Haddock**, the ship's cat.

- **A 300 m greybox container ship**: hull, accommodation block, an eight-deck external stair tower,
  bridge with wings, ~1,000 visible deck containers built from the cargo plan, walkways and
  cross-deck passages between the bays. It's a long walk to the bow.
- **Honest ship handling** (3-DOF manoeuvring model): about 22 kn at Nav Full, minutes to gather way,
  ~2.4 km and 9 minutes to crash-stop, a 4.6 L turning circle, propeller wash over the rudder (a kick
  ahead steers a stopped ship), a bow thruster that stops working above ~5 kn, wind pushing on the
  container stacks.
- **Sea and motion**: Gerstner waves from a Pierson–Moskowitz wind sea. The same waves drive the
  shader and the hull's heave, pitch and roll. Roll period comes from GM, which comes from your cargo.
- **The cargo plan is the source of truth**: draft, trim, GM, roll period and windage all follow it.
  It flags overstows before you commit a lift (bury a Rotterdam box under three New York boxes and
  you'll meet them again in Rotterdam).
- **Day, night, sun, moon and stars**, with time compression and "drop to ×1" events.
- **Real bridge instruments**: five working screens on the console. **Radar** with sweep, sea clutter
  and ARPA vectors; **ECDIS** with route, track and AIS targets; **conning** (heading, rudder, rpm, wind);
  **AIS** target list with CPA/TCPA; **load/stability** with inclinometer, drafts, GM and a stow profile.
  Look at one and press E to lean in. Red night palette after dark.
- **Traffic**: seven ships around you at all times, as radar echoes, AIS targets and lit greyboxes on the
  horizon. Close-quarters situations sound the CPA alarm and drop time compression.
- **"Modernized PS1" picture**: modern lighting and PBR at ~360 lines with 15-bit dithered colour,
  point-sampled procedural textures (corrugated boxes, rust streaks, deck plating). F7 cycles modes.
- **Weather**: a whole voyage's worth of fronts, showers, gales (the odd one building to a storm), thunderstorms and fog, rolling in and
  out on their own schedule. Wind-driven rain that never falls indoors, rain beading and running down the
  bridge windows, wet decks going glossy, whitecaps, clouds drifting downwind, lightning flickering
  inside distant clouds, fog that swallows the bow. Synthesised wind, rain and thunder, muffled once
  you're indoors. The sea builds with the wind and swings round slowly when it shifts.
- **Spray over the bow**: steam into a head sea and the bow slams. Spray goes up off the flare and
  streams aft on the wind, and a thud comes up through the steel. In a force 6 that happens about once a
  minute; in a gale, on most waves. Only a really big slam in a gale gets salt as far as the bridge windows.
- **Green water**: in a storm at sea speed, the sea comes over the forecastle bulwark as solid
  water: a couple of hundred tonnes at a time. It floods the forecastle, piles up against the
  breakwater, runs aft along the walkways and pours back over the side. The deck water is simulated
  (a shallow-water grid), so it runs aft when the bow lifts and to leeward on a roll. Stand in it
  and it drags you along. Stand in a big one and it knocks you off your feet. Slow down and it stops:
  the bow wave and the pile-up against the flare both grow with speed. Deck crew go inside at force 8.
- **Lost containers**: keep pushing a storm at full speed and the water that comes over the
  breakwater hits the front of the first bay. The lashings stretch, then work loose: the bosun tells
  you, and the stack visibly racks with the roll. Ignore him and the stack goes. The twistlocks shear,
  and the boxes tumble over the side, hit the sea, and drift away astern, low in the water, until they
  sink. They're gone from the cargo plan, so draft, trim and GM change with them, and the save keeps
  the tally.
- **Parametric roll**: the one that really empties container ships. With a wave about her own length
  running along her, her stability swings: crest amidships and her GM drops, trough amidships and it
  rises. If that happens twice per roll, it pumps the roll like a swing. Head into a storm at full
  speed and a few degrees become 28° in a handful of rolls. The roll monitor on the LOAD / STAB screen
  calls it (roll period about twice the period of the GM swing, read off the drafts), the hull groans
  at the end of every big roll, and the lashings across the whole deck start to go, outside stacks
  first. The cure is to change speed or heading, which detunes it. In the calibration tests, half an
  hour of storm head-on at 17 kn rolls off 24 boxes (the first after about five minutes). At 10 kn,
  the same storm rolls her 9° and costs nothing. Add the green water and an hour at 17 kn costs 59.
- **Rain on deck**: raindrops splash where they land around you: on the walkway, hatch covers, box tops and
  the bridge wing, but not under a roof. Puddles collect by the bulwarks, on the forecastle, on the
  after deck and in the corners of the bridge wings. They fill in a downpour, take an hour or so to
  drain and dry after it stops, ripple with every drop, slop to the low side as she rolls, and sheet
  over the side in a heavy roll. Green water fills the foredeck ones with sea. Walk through one: splosh.
- **Wipers**: straight-line wipers on every front window, run from the switch on the console (E:
  auto / off / intermittent / slow / fast). Auto follows the rain and spray. The blades clear a strip
  that beads up again as the rain refills it. You can hear the motors, the swish and the clunk.
- **The shipping forecast**, four times a day at the BBC's times, for the sea area you're in:
  *"Plymouth: West 4 to 6. Rain, then fair, then rain. Moderate, occasionally poor. Rough."*
- **The horn.** Hold **H**. Also press **J**. PITIPEWPEW WIW WIW.
- **Save anywhere** (F5/F9), down to where you were standing on the deck.
- **NPCs from the studio generators**: crew from **BadCharacters** (a `.badfaction.json` merchant-navy crew),
  Haddock from **BadZoo** (cat, seed 7). Pet the cat. Talk to the crew.

## Controls

| | |
|---|---|
| Walk / sprint / jump | WASD · Shift · Space |
| Use (helm, crew, cat, read a screen, wiper switch) | E |
| Reading a screen | mouse wheel = radar range / chart zoom · E or Esc to step back |
| Zoom (binoculars-lite) | right mouse (hold) |
| Horn | **H** (hold) · J (don't) |
| At the helm | A/D wheel (autopilot on: ±1° per press) · W/S telegraph · Space midships · P autopilot · Z/X bow thruster |
| Time compression | `[` / `]` |
| Save / load | F5 / F9 |
| Horizon comfort (0 / 50 / 100 % level horizon) | F6 |
| Picture: Off / Crisp / PS1 / Chunky | F7 |
| Full text readout (debug) | F2 |
| Hold one kind of weather (testing) | F8 |
| Mouse / help | Esc · F1 |

## Running it

Requirements: **Godot 4.8 .NET** and the **.NET 10 SDK** (Godot 4.8's C# packages target net10.0).

1. Open `project.godot` in Godot 4.8 (.NET). The first open imports the GLBs.
2. Press **Build** (hammer), then **Play**.

Headless checks, no editor needed:

```bash
dotnet test tests/DeepWater.Sim.Tests
```

```bash
dotnet build DeepWater.csproj
```

Screenshots from the command line (handy for reviews, and for whichever AI inherits this mess):

```bash
godot --path . -- --shot=bridge.png --view=wing --time=03:47 --frames=90
```

Views: `bridge`, `helm`, `wing`, `portwing`, `deck`, `bow`, `fore`, `windlass`, `breakwater`, `stern`, `aft`, `haddock`.
Also `--examine=radar|ecdis|conning|ais|load` (lean in to a screen), `--retro=off|crisp|ps1|chunky`, `--size=1280x720`,
`--weather=fair|cloudy|rain|showers|gale|storm|thunder|fog`, `--wipers=auto|off|intermittent|slow|fast`,
`--greenwater=2 [--greenat=40]` (put a sea that many metres over the forecastle bulwark, N frames before the shot),
`--spray=1 [--sprayat=12]` (throw bow spray that many frames before the shot),
`--lashings=1 [--lashat=20]` (wear the tallest exposed stack's lashings that much; 1 sends it over the side),
`--roll=28 [--rollat=60]` (heel her that many degrees, N frames before the shot),
`--puddles=0.8` (hold every deck puddle at that fill), `--at=x,y,z,yaw,pitch` (stand anywhere: ship-local metres, radians). A later flag overrides an earlier one.

## Layout

```
src/Sim/      pure C# simulation: ship dynamics, waves and sea state, weather and forecasts, bow spray, green water and lashings, wipers, hull motion and parametric roll, deck puddles, cargo, hydrostatics, traffic, geo, clock, saves (no Godot)
src/Game/     Godot nodes: ship controller, world anchor, ship builder, ocean, sky, rain, rain splashes, puddles, spray, deck water, wipers, weather audio, traffic, player, crew, Haddock, HUD, horn, retro view
src/Game/Instruments/  the bridge screens: radar, ECDIS, conning, AIS, load/stability, pixel font
shaders/      ocean, sky (clouds, lightning), rain drops, window glass (rain, wipers), deck water, rain splashes, puddles, retro dither
tests/        xUnit tests for src/Sim (101 of them, run headless)
tools/assets/ generate.sh + the crew faction file: regenerates NPC GLBs from BadCharacters / BadZoo
assets/generated/  the generated GLBs (+ recipes), committed so the game opens without Node.js
docs/         design brief, architecture, asset pipeline
```

*Studio motto #001: code shall remain understandable to whichever AI inherits this mess.*
