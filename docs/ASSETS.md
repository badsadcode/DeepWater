# Assets: crew and animals

Deep Water doesn't hand-model its NPCs. They come from the studio's procedural generators, which
both export game-ready, rigged, animated GLBs with seed-reproducible recipes:

| Generator | Repo | What it gives us | Contract |
|---|---|---|---|
| **BadCharacters** | `badsadcode/BadCharacters` | Humanoid crew: 25-bone Unity-Humanoid-named skeleton, sockets, 270+ clips | BadCharacters `docs/RIG.md` |
| **BadZoo** | `badsadcode/BadZoo` | Quadrupeds: Haddock, and anything else that walks on four legs | BadZoo `docs/RIG.md` |

Shared conventions we rely on: metres, +Y up, **facing +Z**, feet on y = 0, identity bone rests,
clips in place (move the root yourself), clip names in plain English.

## Regenerating

```bash
tools/assets/generate.sh                  # 5 crew (seed 11, realistic) + Haddock
tools/assets/generate.sh --crew-count 12 --crew-seed 300 --style boxy
```

Needs Node 18+. The script clones both generators into `.cache/` (git-ignored), runs their CLIs and
writes into `assets/generated/`. Then open the project in Godot to import. The outputs are
committed, so nobody needs Node.js just to play.

## The crew: `tools/assets/merchant_crew.badfaction.json`

A BadCharacters faction file (format: BadCharacters `docs/FACTIONS.md`). Base look `worker`:
hard hats, beanies, hi-vis, boiler-suit colours (orange, navy, charcoal), gloves, boots, the
occasional beard. Roles: able seaman (most of them), bosun, engineer, deck officer, cook. No weapons:
it's a merchant ship.

Clips exported per crew member (keep the list short, every clip costs file size):
`Idle, Walk, Run, LadderUp, LadderDown, OpenDoor, CloseDoor, SitIdle, SitType, SitEat, SitDrink,
Talk, Wave, Drink, Hammer, Weld, FishCast, DropAnchor, RaiseAnchor, Sleep`.
The door and sit clips carry their prop geometry (hinge, seat and table heights) in glTF extras,
handy when we build real doors and mess-room chairs to match.

Each character ships with `_LOD0/1/2` meshes on one skeleton; `GltfActor` turns those into Godot
visibility ranges (switching at 18 m and 55 m).

The current five, as the generator named them:

| File | Role | Where aboard |
|---|---|---|
| `001_able-seaman-mesh` | AB Mesh | forecastle, chipping rust |
| `002_engineer-bonebridge` | Engineer Bonebridge | aft deck, welding the mooring winch |
| `003_bosun-vertex` | Bosun Vertex | patrols the starboard walkway |
| `004_deck-officer-skinner` | Officer Skinner | on watch on the bridge |
| `005_cook-lowpoly` | Cook Lowpoly | coffee break by the lifeboat |

## Haddock

BadZoo `cat`, seed 7: an orange tabby with green eyes, 0.34 m tall, 1,240 triangles. The generator
named him "Marmalade". He's Haddock now. Useless but cute.

Clip speeds from the GLB extras (move the root at this speed and the paws don't skate): Walk
0.227 m/s, Trot 0.876 m/s, Gallop 2.62 m/s. Also Idle, Eat, Sit, Sleep, Jump, Roar (at this size,
a meow), Attack, Hit and Death. Death is not used. Haddock is immortal.

## Known gaps

- Godot doesn't import glTF animation `extras`, so loop flags are listed in `GltfActor.Looping` and
  clip speeds are constants in `Haddock.cs`. If the generators change speeds, update those.
- BadCharacters' Walk clip has no speed in its extras; crew walk at 1.25 m/s. A little foot-skate is possible.
