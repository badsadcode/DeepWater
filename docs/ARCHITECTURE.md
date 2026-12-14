# Architecture

How Deep Water is put together, and why. Read this before changing anything that moves.

## Two layers

| Layer | Folder | Depends on | Tested by |
|---|---|---|---|
| **Simulation** | `src/Sim` | nothing but .NET | `tests/DeepWater.Sim.Tests` (xUnit, headless) |
| **Game** | `src/Game` | Godot + Sim | running it (`DevShots` screenshots for unattended checks) |

All the physics and bookkeeping (ship handling, waves, hull motion, cargo, hydrostatics, geography,
time, saves) is plain C# with no Godot types. It's deterministic, runs in double precision and is
unit-tested against real-world handling figures. The Godot layer turns that state into pictures,
sound and input. If you are tempted to put maths in a Node, put it in `src/Sim` and test it.

## The ship is the origin

The single most important decision in the project:

> **The ship never moves. The world moves around it.**

`ShipBuilder` (hull, house, cargo, crew, player) sits at the scene origin with an identity transform,
forever. `WorldAnchor` is the parent of everything that is *not* the ship (sea, sun, moon, later
other vessels and ports) and each frame takes the **inverse** of the ship's pose (heading, pitch,
roll, heave, sinkage, trim).

Why:

1. **Walking on a moving ship just works.** The player is an ordinary `CharacterBody3D` on a static
   floor. No moving-platform jitter, no sliding off a rolling deck. The horizon heaves beyond the
   railings and the deck stays steady underfoot, which is the feel the brief asks for.
2. **Float precision.** Rotterdam to New York is 6,000 km. Godot uses 32-bit floats, which jitter
   visibly kilometres from the origin. The sim runs in doubles. The scene only ever sees positions
   *relative to the ship*, so it stays precise mid-Atlantic.
3. **Comfort options are a camera setting.** `PlayerController.HorizonLock` (F6) counter-rotates
   the camera by part of the ship's tilt: 0 = horizon moves (realistic), 1 = horizon level (deck tilts).

Consequences to keep in mind:

- The **sky shader** gets the world's tilt (`sea_from_render`), so the horizon and stars tilt
  with the sea, not the camera.
- The **ocean shader** gets each wave's phase at the ship's position, computed on the CPU in
  double precision. The mesh stays centred under the ship.
- Loose objects (later) should feel the ship's motion: apply the ship's acceleration and tilt as a
  fake gravity direction in ship space, not real rigid-body motion.
- **Other vessels and ports** go under `WorldAnchor`, placed with `WorldAnchor.SeaToLocal(east, up, north)`.
- **Docking contact** (hull vs quay, fenders) is a sim problem: the ship's outline in sea-frame
  doubles against the quay polygon, resolved in `ShipDynamics` as forces. Godot physics can't do it,
  because the ship is static in the scene.
- **The ocean is drawn through the hull.** Fine while the hull is solid, but engine rooms below the
  waterline need a water-exclusion mask (stencil or depth pre-pass from a hull-interior volume).
  Known, deferred.

## Frame order

`ShipController` (priority −100) → `WorldAnchor` (−50) → everything else (0).

1. `VoyageClock.Advance(realDelta)` → simulated delta (×1…×300, or a "sleep until 07:00" skip).
   Then `StepWeather`: the weather at the new time, the sea catching up with it, gusts into the wind,
   deck wetness, the restricted-visibility alarm, and the shipping forecast when it's due.
2. `ShipDynamics.Step` (surge, sway, yaw; sub-stepped ≤ 0.1 s, so high compression is safe).
3. `HullMotion.Step` (heave, pitch, roll as damped oscillators chasing the wave surface under the hull;
   roll with a GM that swings with the waves along her: parametric roll), then `RollMonitor` watches it.
4. `ShipController.Pose` = attitude + heave − sinkage (+ static trim).
5. `WorldAnchor.Transform = Pose⁻¹`; ocean and sky read the new state.

6. `TrafficSim.Step` moves the other ships; `WatchTraffic` raises CPA alarms.
7. `StepSpray`: bow slams (`BowSpray`, sim time), spray in flight towards the bridge, spume, the water
   landing on the windows, and the wipers (`Wipers`, real time, so they don't go cartoon-fast at ×60).
8. `StepGreenWater`: `ForedeckSea.Step`, the sea against the forecastle, the deck-water grid and the
   lashings of the stacks it reaches (see "Weather on screen"). Lost boxes leave the `CargoPlan` here.

Anything that needs the player's attention calls `Clock.DropToNormal(reason)`. Today: taking the
helm, arriving at a skip time, a new ship coming inside 1 nm CPA within 12 minutes, and visibility
dropping below 2 nm.
Planned: course alterations, faults, port approaches.

## Simulation notes

**Ship handling** (`ShipDynamics`): surge, sway and yaw with added mass. Thrust ∝ n|n| (weaker
astern); resistance balances max thrust at service speed. Rudder lift uses inflow = ship speed +
propeller race, so kicks ahead steer. Speed bleeds off in turns. The bow thruster fades out by ~5 kn.
Wind force uses apparent wind on frontal and lateral windage, and the windage comes from the cargo
plan. Rudder (2.5°/s) and engine (0 → full in 90 s) move at finite rates; the autopilot is a PD
controller that turns the same wheel. Tuned to these figures (see `ShipDynamicsTests`):

| | Ours | Typical 300 m box ship |
|---|---|---|
| Nav Full | 22.0 kn | 21–23 kn |
| Speed after 10 min from stop at Full | 15 kn | |
| Crash stop from Full Ahead | 2.4 km, 9 min (8 L) | 8–13 L |
| Tactical diameter, hard over | 4.6 L | 3–5 L |
| Rate of turn, hard over at Full | 44°/min | |

Not modelled yet: shallow-water squat, bank suction, ship-to-ship interaction, tugs, anchors,
current. Each slots into `Forces()` as one more term.

**Waves** (`WaveField`, `WaveSpectrum`, `SeaState`): up to 12 Gerstner trains. A `WaveSpectrum` has six
trains with fixed lengths (15 to 480 m), directions and phases. Only their heights follow the wind, spread
by the Pierson–Moskowitz spectrum (Hs = 0.21 U²/g), so a rising wind grows the sea without the surface ever
jumping. `SeaState` lags the wind (it builds over hours), and when the wind swings more than 40° it grows a
new wind sea in the new direction while the old one fades out over 30 minutes (that's where 12 comes from).
Seeded: same seed, same sea, on every machine.

**Weather** (`WeatherTimeline`): a chain of spells (fair, cloudy, rain, showers, gale, thunder, fog), each
6–30 hours long and blending into the next over up to 3 hours. They follow a hand-tuned North Atlantic
pattern: cloud then rain, a gale after a front, showers in the cold air behind it, fog only in light
winds, and the wind veering as fronts pass. Showers and thunder come in cells of about an hour, and frontal
rain in bands. Heavy rain cuts visibility to about 1.5 km. The timeline is a pure function of
(seed, time), so a save stores only the seed. Gusts are a few overlapping sines on top of the mean wind.
`ShipController.OpeningSeed` picks the first seed where 03:47 on the first morning is rainy with a fresh
breeze, because that's how the design brief opens. F8 holds one kind of weather for testing.

**Forecast** (`Forecast`): Beaufort, Douglas sea state and visibility words, the BBC sea areas around the
British Isles, and a 24-hour forecast in shipping-forecast style ("Plymouth: West 4 to 6, veering
northwest later. Rain, then fair. Moderate, occasionally poor. Rough."). Broadcast at 00:48, 05:20, 12:01
and 17:54 ship's time, as a notification and scrolling across the bottom of the AIS screen.

**Hydrostatics** (`Hydrostatics`): displacement → mean draft, LCG vs LCB → trim, KG vs KM → GM,
GM → roll period (T ≈ 0.76·B/√GM). Hand-calculator grade, not a loadicator, but a top-heavy
load *feels* top-heavy: slow, lazy rolls. Fill every slot with 30 t boxes and GM goes negative.
Don't.

**Parametric roll** (`HullMotion`, `RollMonitor`, `ParametricRollTests`): roll is
φ'' = ω²·(target − GM(t)/GM·GZ(φ)) − 2ζω·φ' − q·φ'|φ'|. The target is the wave slope under the beam,
as before. GZ(φ) = sin φ·(1 + 1.2·sin²φ) stiffens as the deck edge goes under. ζ = 0.035 is low for
small rolls, and q = 0.4 takes over at big ones. GM(t) = GM − 0.45·relief, where relief is the sea
amidships minus the mean of the sea at ±0.4 L: crest amidships, GM down. That's a damped Mathieu
equation. When the GM swings at about twice the roll frequency and by more than about 4ζ of itself,
the roll grows by itself. With the opening load (GM 5.15 m, roll period 16 s) that happens head-on
to a 240 m wave at about 17 kn (encounter 8.5 s). So a storm on the nose at full speed builds 25–28°,
and easing to 10 kn detunes it (9°). `RollMonitor` raises the alarm when the roll is past 10°,
building, and its period is 1.6–2.5 times the period of the relief (what draft sensors fore, mid and
aft would see). Pitch would be the textbook signal, but in a mixed sea it follows the longest waves,
not the ship-length ones that do the pumping. It also warns of heavy rolling past 22° from any cause.

**Deck puddles** (`DeckPuddles`, `DeckPuddleTests`): about fifty fixed, seeded puddle sites: the camber
hollows by the bulwark along both walkways, the forecastle, the after mooring deck, and the outboard
corners of the bridge wings. Each has a depth of up to 6–16 mm. Rain adds 25 mm/h × rain × catchment
(how much deck drains into it). The scuppers take depth/(600–1500 s), and wind and sun evaporate
0.4 + 0.06·wind + 1.5·sun mm/h. Past full, it overflows. The water runs to the low side as a damped
spring (2.5 s, ζ 0.55) towards an offset set by the tilt. Past a slope of 0.05 it sheets off over
the side at 50% per second per 0.1 of extra slope, so a heavy roll sweeps the deck. Green water fills
any foredeck site whose grid cell is wet. `Settle` jumps to the steady level for the weather (new
voyage, load, F8). The tests: a downpour fills them in 20 minutes; an hour of breeze and sun after it
dries them; drizzle leaves them a fifth full; ±15° of roll empties them.

**Cargo** (`CargoPlan`): stacks per bay and row; tier < `HoldTiers` is below the hatch covers.
Boxes only come off the top. `PreviewBuried` warns before a lift; `FindOverstows` and
`DischargeList` show what you'll have to shift at each port. Every way of moving a box (crane,
hired crew, save file) goes through this class.

**Traffic** (`TrafficSim`, `Collision`): seven ships kept 7–11 nm around us (the first fill starts
from 2 nm, so there's company at once), moving in straight lines, despawned past 13 nm. They don't
manoeuvre yet: COLREGS behaviour is a later job, and right now it's on you to give way. CPA/TCPA is
the textbook relative-motion calculation. Traffic isn't saved; loading regenerates it.

**Geography** (`Geo`): seven ports, four routes with rough sea-lane waypoints (Gdańsk–Rotterdam
goes round Skagen: a 14,000 TEU ship can't use the Kiel Canal). The sim runs on a local tangent
plane anchored at `ShipController.Origin`; re-anchor every few hundred miles (not yet needed: the
first voyage starts at the Lizard).

## Bridge instruments

Five real screens on the front console (`Instruments/`), port to starboard: **AIS**, **radar**,
**conning**, **ECDIS**, **load/stability**. Each is an `InstrumentDisplay` (a 2D `Control` that draws
with `_Draw`) inside a 320×240 `SubViewport`. `InstrumentScreen` shows that viewport's texture as the
emission of a glossy glass quad, so the screens light the bridge a little and reflect the sky. E on a
screen leans the camera in square-on (`PlayerController.Examine`). The mouse wheel goes to the display
(radar range, ECDIS zoom), and the helm keys still work while you read. Displays only *read* the sim;
they never change it. After dark, `BridgeInstruments` switches them to the red night palette and dims them.

Text uses `PixelFont`, a 5×7 bitmap font drawn with rectangles. It looks identical on every machine
and suits the resolution. Adding an instrument: subclass `InstrumentDisplay`, draw in `_Draw`, and add
it to the list in `BridgeInstruments._Ready`.

The radar sweep and blinking run on real time, not ship time, so the antenna doesn't spin at ×300.

## The picture: "modernized PS1"

Modern lighting and PBR, rendered at low resolution. `RetroView` is a `SubViewportContainer` that
holds the entire 3D world. Its `StretchShrink` is picked so the picture is about 360 lines tall.
`shaders/retro_dither.gdshader` quantises each pixel to 15-bit colour (32 levels per channel) with a
4×4 Bayer dither, and the result is scaled up with nearest filtering. F7 cycles Off / Crisp 540 /
PS1 360 / Chunky 240. The HUD lives outside the RetroView, so text stays sharp.

Surfaces get small procedural textures (`ProceduralTextures`): corrugated container steel, rust-streaked
hull plate, welded deck plating, grime. They are built in code from tileable value noise, include normal
maps, are point-sampled, and are mapped triplanar in object space, so the greybox meshes need no UVs.
`ShipBuilder.Surfaces` says which material gets which texture. The NPC models' textures are point-sampled too.

## Weather on screen

- **Sky** (`SkyAndSun`, `sky.gdshader`): a cloud deck ~1.5 km up (lower in rain), as fbm noise on a plane
  that drifts downwind in sim time. Cloud dims the sun and takes its shadows away.
- **Fog**: Godot's exponential fog with density 3 / visibility (5% contrast at the visibility range).
  When visibility drops below about 9 km the sky's horizon fades into the fog too.
- **Lightning**: random strikes while there's thunder, mostly far off (a flicker inside the clouds on the
  horizon), sometimes close (a directional light flash over the whole ship). Runs on real time.
- **Rain** (`RainView`, `rain_drop.gdshader`): GPU particles in a box that follows the camera. Drop
  velocity is wind plus fall minus the ship's own speed, turned into the ship's frame, so steaming into
  it gives horizontal rain. Streaks are drawn camera-facing along their velocity, and the shader discards
  any part inside `ShipLayout.Shelters`. That works on every renderer, unlike GPU particle collision.
- **Rain on deck** (`RainSplashView`, `rain_splash.gdshader`; `PuddleView`, `deck_puddle.gdshader`).
  *Splashes*: each physics tick, a few dozen drops are traced along the rain's slant through a 10 m
  disc around the camera, from 25 m above. Where one hits something flat (deck, hatch, box top, wing),
  a crown splash is drawn there. A roof catches the drop, so sheltered decks stay dry without a special
  case. The splashes are a 2048-slot MultiMesh pool, and the shader does all the animation from the
  birth time in `INSTANCE_CUSTOM`. Compatibility packs custom data as half floats, so the clock wraps
  every 16 s and spent slots are zeroed rather than left to wrap round. The ray query object is reused
  and each result is disposed: left to the finalizer, thousands a minute crash Godot's shutdown.
  *Puddles*: one MultiMesh quad per `DeckPuddles` site, 2.5 cm over the plating (not decals, which
  Compatibility doesn't draw). The shader grows a ragged blob with the fill, slides and squashes it
  towards the low side, darkens the floor colour (an instance colour: red plating or the white wing),
  and adds rain rings and wind ruffle as a normal map. `PuddleView.Shape` mirrors the outline, so boots
  splash and splosh (`WeatherAudio.Splosh`) only where a puddle looks to be.
- **Windows** (`window_glass.gdshader`): beads that form and fade, and runners sliding down.
  `ShipController.GlassWetness` beads up within seconds of rain; spume and spray add `WindowSalt`.
  Each drop is drawn as a tiny lens: a dark rim and a glint. Without that, drops against a bright sky
  vanish at 360 lines.
- **Green water** (`BowSea`, `DeckWater`, `Foredeck`, `ForedeckSea` in Sim; `DeckWaterView` in Game).
  The foredeck's geometry (hull outline, stack positions, bulwark, breakwater, the grid) lives in
  `Sim.Foredeck`, and `ShipLayout` hands out float copies of it. That's so the whole chain, from the sea
  to the boxes, runs in xUnit on exactly the deck the game draws:
  - *When*: `BowSea.LevelAboveDeck` gives the sea against the hull at a deck-edge point, relative to the
    deck: wave height × dynamic swell-up (up to ~1.4 at the stem at sea speed) + the stem wave
    (0.6·U²/2g, fading over 25 m aft) − where the deck is (heave, pitch and roll, static sinkage and trim
    included). Calibrated against the sea model in a test: no green water in a force 7 or a gale
    at 17 kn, about 48 an hour in a storm (force 10) at 17 kn, and none in that same storm at 8 kn.
    Storm is a weather kind that only grows out of a gale.
  - *Where it goes*: `DeckWater` is a shallow-water "virtual pipes" grid, 1 m cells over the foredeck
    (50 × 52). Cells are deck, solid (hatch covers with boxes, windlasses) or sea. The breakwater is
    deck with a raised 3 m `Bed`: a ridge a big enough sea piles up behind and pours over. Sea
    cells along the hull get their level from `BowSea` each frame. Water crosses the bulwark (1.3 m
    on the forecastle, a 0.15 m toe plate under the open rails aft of it) at weir rate, and freeing
    ports drain at deck level when the sea is lower. The deck's tilt in the gravity frame is part of
    each cell's level, so pitch and roll move the water. It sub-steps at 25 ms, runs only at ×5 or less,
    and doesn't run at all while the deck is dry and the sea is half a metre or more below the top of the bulwark.
    Plain virtual pipes have no inertia beyond one link, so a green sea would just spread under gravity.
    An upwind momentum term carries flow along. Water that comes over the bulwark brings the sea's speed
    relative to the deck (the ship's speed, running aft), so it keeps going, piles up against what it
    hits, and can top the breakwater. Deck friction is 0.15/s. That's still several times what a steel
    deck gives, but no longer the 0.6/s that let the grid stay stable without the momentum term.
  - *On screen*: a grid mesh whose vertex shader (`deck_water.gdshader`) lifts each vertex by its
    cell's depth from a float texture, with sea cells overtopping the bulwark lifted to the sea's level,
    so a sheet of water pours in. The overtopping height is spread two cells outward so the hull's diagonal
    staircase doesn't draw as spikes. Speed and thinness become white foam.
  - *Consequences*: the first green sea in 20 minutes posts a warning and drops time compression.
    The player is dragged by knee-deep water and knocked off their feet by a deep, fast one. Deck crew
    go inside from force 8. Each green sea also throws a spray burst, a hull thud, and a roar of water
    whose loudness depends on how far you are from the bow.
- **Lashings and lost containers** (`Lashings` in Sim; `LostContainersView`, `ShipBuilder.LeanStack` in Game):
  - *Who's exposed*: `Foredeck.ExposedFaces` finds the deck cells along each stack's open faces: the
    walkway outboard of the outer rows, and the gap ahead of a bay. Bays 0 and 1 are on the grid.
  - *Load*: water running into a face piles up against it. By the momentum balance for a bore
    reflecting off a wall, it rises to R with ρgR²/2 = ρgh²/2 + ρhv². Only what's above the 1.5 m
    hatch cover pushes on the boxes, at ρg(R − 1.5)²/2 per metre of face. A film under 5 cm counts for
    nothing, however fast it runs.
  - *Roll*: every deck stack, not just the foredeck's, feels the sideways acceleration at its centre:
    g·sin φ − φ''·r, with r its height above the roll axis (the waterline). At the end of a swing the
    two add: she's heeled over and being flung back. It's measured against `RackingLimit`, 0.59 g for
    one tier down to 0.44 g for six (taller stacks lever harder on the same rods), and against each
    stack's `Quality` (0.9–1.1, seeded: no two lashing gangs are the same). Stacks with a neighbour
    outboard take 80% of it and can't be worn right through. So a bad roll strips a bay from the
    outside in, with the knock-on helping.
  - *Wear*: the water load over `Lashings.Rating` (15 kN) plus the roll racking makes a utilisation.
    Above 1, every second wears the lashings in proportion to the overload. At 0.45 they're working: there's a
    bosun's warning, time compression drops, and the stack racks visibly. At 1 the stack goes. The whole
    deck stack falls overboard, and the stack inboard of it takes a knock (+0.35 wear). The rating is
    a game number, tuned against this model rather than taken from a lashing manual. `LashingTests`
    holds the result for both together: an hour of a storm on the nose at 17 kn loses boxes (59 as of
    writing, most of them to parametric roll), while the same storm at 8 kn and a gale at 17 kn lose
    none. Under time compression above ×5 the deck water is skipped, but the roll still works the lashings.
  - *On screen*: lost boxes are removed from the `CargoPlan`, which persists. Hydrostatics are
    re-evaluated, and the deck cargo is rebuilt. Each box becomes a `LostContainersView` drifter in the
    sea frame. It is thrown outboard fast enough to clear the side, tumbles, splashes, loses its way in
    a few seconds, then drifts with the wind. It floats low (heavier boxes lower), tilts with the wave
    slope, and floods and sinks after 10 to 40 minutes, or is dropped 4 km off. A steel crash, a scrape
    and a delayed splash are synthesized in `WeatherAudio`. Lashings are re-tightened on load (wear
    isn't saved). The lost-box tally is saved.
  - *Cargo plan*: `CargoPlan.Generate` used to taper whole stacks at the bow, which left the bow holds
    half empty and the first bays with no deck cargo. Now the holds are full and only the deck tiers
    step down towards the outer rows. The opening load is now 2,620 boxes, with slightly
    different draft and trim.
- **Wipers** (`Wipers` in Sim, `BridgeWipers` in Game): straight-line wipers, the ship kind, where a
  vertical blade slides along a rail across the pane. One switch runs all twelve front panes. `Wipers.Clear`
  is a 32-bin strip saying how recently each part of a pane was wiped. The glass shader gets it as
  `wiped[32]` and thins the beads there; rain refills the strip at a rate proportional to the water
  landing. Auto picks a speed from the water rate. The blades stop short of the mullions and the top of the
  pane, so a fringe of drops stays, as on real glass.
- **Bow spray** (`BowSpray` in Sim, `SprayView` in Game): the water level relative to the bow (the
  wave averaged over the flare, minus heave and pitch at the stem) rising faster than 2.3 m/s throws a
  burst. At most one burst per wave, with a strength scaled by how fast the water rose. The threshold was calibrated
  against `SeaState` at 17 kn: a force 6 head sea gives about 12 bursts in 10 minutes, a gale about 70, and a
  following sea none. Bursts are one-shot GPU particles: soft billboard puffs thrown up, pulled down by
  gravity and aft by the apparent wind. `BowSpray.FlightTime` decides whether spray reaches the bridge
  (only big slams with more than about 22 m/s of headwind), and if it does, it lands on the glass
  bridge-distance ÷ wind seconds later.
- **Wet ship**: `ShipController.Wetness` rises in rain and falls over about half an hour after it stops.
  `ShipBuilder.SetWeather` darkens exterior steel a little and makes it much glossier.
- **Sea**: whitecaps on the crests from force 4 up, plus rain-roughened reflections.
- **Sound** (`WeatherAudio`): synthesised wind (it follows the apparent wind where you stand, louder
  higher up, with a whistle above ~28 kn), rain hiss and drop clicks, and thunder (a crack, then a rolling
  rumble, distance / 343 s after the flash). Indoors it all goes through a heavy low-pass filter.
  Slams arrive as a low thud through the hull, not muffled indoors because the sound travels through the steel. On the bridge you hear the
  wiper motors, the blades swishing and the clunk at each end of the stroke.
- **Instruments**: rain clutter on the radar, visibility, wind force and the scrolling forecast on the AIS screen.

Input: the 3D world sits inside a SubViewport, so `Main._UnhandledInput` hands events straight to
`PlayerController.HandleInput` instead of relying on viewport propagation.

## Where things are going

Mapped from the design brief, roughly in order:

1. **Bridge, part two**: ~~instrument screens~~ (done), then a telegraph and wheel you can grab, an overhead panel (lights, horn button, the wiper switch moved up there), and coastlines on the ECDIS.
2. **Weather, part two**: ~~rain, fog, wind sound, thunder, spray over the bow, wipers, green water~~ (done); ~~lashing damage and lost boxes in green water~~ (done); ~~parametric roll~~ (done); ~~rain on the deck (splashes, puddles)~~ (done); next, fog signals from other ships, ice and sea smoke for the northern routes.
3. **Traffic, part two**: ~~AIS ships, radar targets, CPA alarms~~ (done); next, COLREGS behaviour (they give way too), VHF calls, fishing fleets.
4. **Interiors**: accommodation (cabin, galley, mess, lounge), engine room (with the water-exclusion mask), ladders using BadCharacters' `LadderUp/Down`.
5. **Ports**: berth approach, tugs, mooring lines, then crane → tractor → reach stacker, all writing to `CargoPlan`.
6. **Deck work and faults**: reefer alarm → find the bay → fix the plug → watch the temperature fall on the bridge.
7. **Boats**: lifeboat and rescue boat as their own small `ShipDynamics` (same model, different numbers).
8. **Co-op**: the sim is deterministic and server-friendly. The host runs `src/Sim`; clients render.
