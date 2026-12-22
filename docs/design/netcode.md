# Netcode for doopGames: design proposal

Status: **proposal, for discussion**. Nothing here is built yet.

## The goal

Making a networked game should feel like making a single-player game. Co-op, PvP and PvE (players against the game) are game rules, not different technology. You should be able to:

1. Build a game the normal way, with the Platformer Controller, your own scripts and the Animator.
2. Add a **Network Manager** to the scene, pick a player prefab, and press Play with 2 players.
3. Get a working multiplayer game, and test it inside the editor with fake lag, without opening a second program.

The rest of this document is about keeping step 3 true as games get more complex.

## The key idea: your scripts already read input from "a player"

Most gameplay code is "read input, then change the world". The Platformer Controller calls `Input.GetAxis("Horizontal")`. If the engine knows which player an object belongs to, it can make `Input` answer for that player while that object's components run:

- On the **server**, the Platformer Controller on Player 2's character sees Player 2's input, which arrived over the network.
- On **Player 2's machine**, the same code runs with Player 2's local keyboard, to predict their own movement instantly.
- Objects owned by no one (enemies, moving platforms) run only on the server, or see the combined local input when offline.

This makes existing single-player scripts multiplayer-ready without changes. It also gives **local multiplayer** (couch co-op with several gamepads) almost for free. It's the first thing to build, and useful on its own.

## Architecture

### Topology: host or dedicated server, with the server in charge

- **Host (listen server):** one player's game is the server. Best for co-op and casual PvP, and the default.
- **Dedicated server:** the same game, run headless (`DoopPlayer --server`) on a machine or VPS. Needed for competitive PvP or games that keep running.
- The server owns the truth (it's **authoritative**). Clients send input and receive state. This stops most cheating and, crucially, **doesn't require determinism**.

### Why not lockstep or rollback (GGPO-style) by default

Rollback sends only inputs and needs every machine to compute *exactly* the same result. Our physics (Aether/Box2D) uses floating-point maths, which isn't guaranteed to give bit-identical results across CPUs and runtimes. Requiring determinism would quietly break games in ways beginners can't debug. State sync tolerates it.

Rollback stays a possible **later, opt-in mode** for 2–4 player fighting or action games. The snapshot system it needs already exists (see below).

### What gets synchronised

| Piece | How |
|---|---|
| Which objects exist | A `NetworkObject` component marks an object as networked. The server spawns and destroys it on every client. `Instantiate(prefab)` on the server just works. |
| Object state | Each tick (default 30 Hz), the server sends changed **saved fields** (the ones the Inspector shows) and transforms, delta-compressed. Fields marked `[Local]` are not sent. |
| Smoothness | Clients show other objects about 100 ms in the past, interpolated between server updates. |
| Your own player | Client-side **prediction**: your input moves your character immediately. When the server's answer arrives, the client restores its snapshot, applies the server state, and **replays the inputs since then** with `Scene.CaptureSnapshot/RestoreSnapshot`, the machinery the rewind timeline already uses. |
| Hits and shots | **Lag compensation**: when a shot arrives, the server briefly rewinds the other players to where the shooter saw them, using the same snapshots. |
| One-off actions | RPCs: `[ServerRpc] void Fire(Vector2 aim)` is called as `Rpc(Fire, aim)` on a client and runs on the server. `[ClientRpc]` methods go the other way, for effects and sounds. |
| Scenes | `Scene.LoadScene` on the server moves everyone. |
| Players | `NetworkManager` raises `PlayerJoined`/`PlayerLeft`, spawns the player prefab at spawn points, and lists players with their team and ping. |

### Game modes are just rules

- **Co-op:** players are on one team; enemies are owned by the server.
- **PvP:** players have teams; the server decides hits.
- **PvE:** enemy AI runs only on the server, and clients see the results.

Ready-made pieces: `Team`, `Health` (with `[ServerRpc]`-safe damage), `SpawnPoint`, `Scoreboard`, and a simple lobby scene.

### Transport: use existing libraries

- **LiteNetLib** (MIT): reliable UDP, LAN discovery and NAT hole punching. The default.
- **Steam** (Steamworks.NET or Facepunch.Steamworks, both MIT) as an optional transport, for free relays and Steam invites.
- A small, **self-hostable relay and lobby server** that we provide (a Docker image) for **join codes** like `DOOP-4KQ7`. Hosting from home behind a router is where most hobby multiplayer dies, so this matters as much as the netcode itself.
- WebSockets later, if a web build arrives.

## Making it easy to test

- **Play with N players** in the editor: the server and clients run inside one editor process over an in-memory connection, each in its own Game view. No builds, no second program.
- **Network conditions** sliders: latency, jitter and packet loss, so problems show up on your desk, not at launch.
- **A network timeline:** the rewind timeline records every peer, so you can scrub back and see what the server and each client believed at the same moment. Netcode bugs are notoriously hard to see; this is where we can stand out.
- A **network stats** overlay showing bandwidth per object, ping and corrections.

## What has to change in the engine first

1. **Per-player input:** `PlayerInput` and owner-aware `Input`. Local multiplayer comes out of this.
2. **Per-scene `Time` and `Input`:** they're global (`static`) today. Several scenes in one process (server plus clients in the editor) each need their own clock and input. Keep the static API, but back it with "the scene being updated".
3. **Fixed tick for networked games** (done): simulate in fixed steps only, so the server and clients agree on tick numbers. Now built: `Scene.FixedTimestep`, Project Settings > Fixed timestep.
4. **Stable network IDs:** objects already have GUIDs. Add compact per-session numbers for bandwidth.
5. **Field change detection:** the serializer already knows each saved field. Add cheap "changed since last tick" tracking.

## Suggested phases

1. **Local multiplayer:** per-player input, `PlayerInput`, and join by pressing a button on a new gamepad. Shippable on its own.
2. **State sync:** `NetworkManager`, `NetworkObject`, spawning, field and transform sync with interpolation, and hosting or joining by IP over LiteNetLib. In-editor multi-player testing with lag sliders.
3. **Responsiveness:** prediction and reconciliation for owned objects, lag compensation, and RPCs.
4. **Getting connected:** the relay and lobby server, join codes, and the Steam transport.
5. **Optional rollback mode** for small competitive games, with determinism checks that warn when machines disagree.

## Open questions

- Who runs the relay: should we offer a hosted one, or only the self-hostable image (plus Steam)?
- Tick rate and bandwidth budget defaults: 30 Hz is a good start for 2–8 players.
- How much should be automatic? Proposal: sync every saved field of a `NetworkObject` by default, with `[Local]` to opt out. Simple, but chatty; the stats overlay shows the cost.
