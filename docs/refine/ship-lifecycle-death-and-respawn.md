# Ship lifecycle death and respawn

Status: Player death and respawn are implemented as described below. The remaining construction, ownership, revival, and transfer proposals are still draft.

## Implemented player death and respawn

- Death keeps the player bound to the inactive ship. Movement, firing, and abilities are unavailable. The existing alert modal offers a **Respawn** button; closing the window cannot bypass that action.
- The host automatically respawns the player after `general.respawn_interval` milliseconds (default **90000**, or 90 seconds). The same host transition handles manual requests. Revival during the wait remains out of scope.
- The original startup position and rotation belong to the player session. They and the pending respawn deadline survive world capture/restoration.
- Camera and viewport audio listeners remain active during the death wait, suspend when respawn starts, and resume once the new life is ready. Client presentation waits for both item and gameplay state.
- The host reuses the ship and retains inventory, equipment, and hotbar bindings. Health and shields reset to full, battery charge to zero, behaviours and conditions are cleared, and weapons are reloaded with cooldowns reset. Weapon shot sequences remain increasing across lives so network and presentation filters accept new shots. Ability cooldowns are not currently supported by the ability runtime.
- Each respawn assigns a new network entity identity and advances the player's control generation. Existing topology, item, gameplay, and movement replication reconstruct the new life on clients and reject previous-life requests. This does not use or implement ship transfer.
- Agents use `AgentSpawner` for timed spawning and recycling; `SpawnInterval` is measured in milliseconds (default **1000**). Spawning fixtures have been removed.

The historical audit and open questions below remain context for the broader lifecycle work; the implemented rules above supersede their player-death and respawn questions.

Define ship construction, player readiness, agent ownership, death, and respawn together. Establish lifecycle guarantees first, then remove gameplay checks that become redundant. Death and respawn must be decided before treating every missing ship as a disconnect or implementation error.

## Settled constraints

- Ships own inventory, equipment, ability grants, `AbilitySet`, and active effects. Player hotbars and agent policies select actions; the shared ability runtime executes them on the host.
- The intended rule is that every published gameplay ship has a player or an agent, and every player who has left loading has a valid ship.
- Clarify whether “every spawned ship has an agent” means a default agent replaced during initial player binding, or simply that every non-player ship has an agent. Do not assume both controllers should execute on a player ship.
- The user explicitly rejected ownership-conflict checks scattered across `PlayerSession`, `HostileShipAgent`, `ShipController`, and topology application. These checks were removed. Do not reintroduce them or move them into another generic binding helper.
- `ShipTransferService.TransferShip(int playerId, ShipController playerOwningShip, ShipController newShip)` immediately throws `NotImplementedException`. Its deferred scope includes the ships' inventories, equipment, and ability sets. Transfer policy belongs there; this plan does not implement it.
- Ship transfer should not become a recurring requirement for unrelated ability, inventory, equipment, or agent work. Discuss respawn's relationship to it once as an explicit lifecycle decision.
- Simulation is host-authoritative at 60 physics steps per second; replication runs at 30 Hz. Keep recurring work allocation-conscious. Network additions must use positional arrays and scalar values with numeric entity references.

## Verified current behaviour

| Area | Current behaviour | Consequence |
| --- | --- | --- |
| Loading completion | `GameSessionFactory` calls `LocalPlayerBindings.VerifyReady` before activating synchronization. Client initialization also checks its ship and binding. | A local ship binding is required at loading exit. Readiness does not explicitly verify every aspect of Godot object validity and world registration. |
| Generic construction | `ShipFactory.Create` can return an unbound ship. | Decide whether construction may be temporarily incomplete internally. |
| Generic publication | `GameWorld.SpawnEntity` can publish a ship with neither controller. | The intended published-world invariant is currently false. |
| Enemy spawning | `WorldSpawningController` assigns a hostile agent before publication. | The dedicated enemy path establishes its controller. |
| Replicas | NPC replicas have no agent; world agent registration currently requires host authority. | A local-object interpretation of the invariant needs an explicit replica design. |
| Restoration | Saved ships may lack both an agent and player binding; participant bindings may be empty. | Restoration does not establish the proposed invariant. |
| Actual entity removal | `DestroyEntity` and direct ship release can leave a registered participant with no ship. | Loading readiness does not guarantee the invariant throughout gameplay. |
| Normal disconnect | Participant and ship are removed. | Preserve this working cleanup path unless disconnect policy changes. |
| Combat death | The ship body remains as a wreck. | A dead ship can still be the player's valid ship; valid must not mean alive. |

The last lifecycle discussion was an audit only. No default agents, death rules, respawn flow, or reductions based on these proposed guarantees were implemented.

## Decisions to refine

### Construction and agents

1. Define the guarantee's boundary: fully constructed factory result, world publication, or entry into active simulation. Temporary assembly and teardown states need a clear scope.
2. Choose default behaviour for a ship created without a player. Idle unless assigned a combat policy is a candidate, not an accepted decision. The existing `HostileShipAgent` should not automatically make every generic ship hostile.
3. Decide how replicas represent an NPC controller: inactive agent object, controller metadata, or a guarantee scoped to the authoritative world. Clients must not execute authoritative AI or abilities.
4. Define how fresh creation and restoration establish the same complete state before observers see it. Decide how incompatible saved states are handled.

### Death and wrecks

1. What distinguishes alive, disabled, dead wreck, revivable, and permanently destroyed? Which transitions apply to players and NPCs?
2. Does a dead player remain bound to the wreck? What happens to movement, firing, abilities, targeting, camera, and input?
3. Which behaviours expire, survive, or are removed on death? What happens to queued actions, reloads, resources, and equipment-granted abilities?
4. Do inventory and equipment remain on the wreck, become loot, or disappear? Who may interact with them, and when is the wreck removed?
5. How does revival differ from respawn? Define eligibility, restored resources, position, and whether existing effects remain.

### Respawn and removal

1. Is respawn immediate, delayed, requested by the player, or conditional? Is there a waiting or spectator phase, and does the player leave active gameplay during it?
2. Is the original ship revived/reset, or is a new ship constructed? Define entity identity and the lifetime of the old wreck.
3. Specify starting inventory, equipment, grants, effects, resources, faction, and squad. Do not silently copy state between ships.
4. Decide whether respawn needs the deferred transfer service or is a distinct destroy/create lifecycle operation. Do not implement a hidden transfer path.
5. Decide how actual ship deletion affects its participant: leave gameplay, respawn, or end the session. Removing the participant was suggested during the audit but is not settled policy.
6. Cover disconnect and reconnect during death or respawn, NPC replacement, and save/restore during any waiting phase.

### Readiness and replication

Define which lifecycle phases permit no ship. For active gameplay, decide whether readiness must establish that the ship is registered in the world, is a valid Godot object, and is not queued for deletion. Keep this separate from whether it is alive.

Specify authoritative publication order for death, wreck state, revival, respawn, containers, ability state, and player readiness. Late join and restoration must reconstruct a coherent phase. Retain stale-request protection for packets and queued actions from earlier phases.

## Proposed implementation sequence after refinement

1. Agree on a lifecycle transition table covering player ships, NPC ships, replicas, and restored state.
2. Establish controller and ship readiness through construction and publication, without adding transfer-policy checks throughout consumers.
3. Implement death, revival, destruction, and respawn transitions at their chosen boundaries.
4. Update snapshots and restoration for the agreed state model; define any compatibility change.
5. Only then simplify consumers whose execution phase guarantees a valid ship.

Potential simplifications include one ship-simulation pass instead of separate nullable player and agent passes, removing shipless filtering from active movement baselines, and removing the active client prediction branch that silently returns when its ship is absent. These are candidates, not instructions to delete checks now.

Keep checks required by loading, teardown, malformed or delayed network messages, and independent gameplay eligibility. A valid controller does not imply an alive ship or an available ability.

## Acceptance coverage

- Player and NPC creation publish complete controller bindings; failed construction publishes nothing and cleans up.
- Loading ends only in the agreed ready state; the guarantee remains true across every active lifecycle transition.
- Death preserves or removes bodies, contents, effects, and bindings exactly as specified.
- Revival and respawn do not duplicate items, agents, subscriptions, or ability state.
- Disconnect, direct deletion, and teardown release the right objects without leaving active shipless participants.
- Replicas never execute host AI; late join and restoration reproduce each supported phase.
- Delayed requests from an earlier life or ship cannot affect a new life or ship.
- Existing hotbar activation, agent support, equipment grants, and networking remain covered.

## Code entry points for the next context

- `sMPGWM.Game/Scripts/ShipSystem/ShipFactory.cs`
- `sMPGWM.Game/Scripts/ShipSystem/ShipController.cs`
- `sMPGWM.Game/Scripts/ShipSystem/ShipTransferService.cs`
- `sMPGWM.Game/Scripts/WorldSystem/GameWorld.cs`
- `sMPGWM.Game/Scripts/WorldSystem/GameWorld.Spawning.cs`
- `sMPGWM.Game/Scripts/WorldSystem/GameWorld.Restoration.cs`
- `sMPGWM.Game/Scripts/WorldSystem/AgentSpawner.cs`
- `sMPGWM.Game/Scripts/WorldSystem/GameWorld.Respawn.cs`
- `sMPGWM.Game/Scripts/PlayerControllerSystem/PlayerRespawnController.cs`
- `sMPGWM.Game/Scripts/NetworkSystem/NetworkManager.Respawn.cs`
- `sMPGWM.Game/Scripts/WorldSystem/PlayerSession.cs`
- `sMPGWM.Game/Scripts/GamePlaySystem/GameSessionFactory.cs`
- `sMPGWM.Game/Scripts/GamePlaySystem/GameplaySimulation.cs`
- `sMPGWM.Game/Scripts/GamePlaySystem/HostileShipAgent.cs`
- `sMPGWM.Game/Scripts/PlayerControllerSystem/LocalPlayerBindings.cs`
- `sMPGWM.Game/Scripts/NetworkSystem/NetworkManager.cs`
- `sMPGWM.Game/Scripts/NetworkSystem/SynchronizationCoordinator.cs`

Earlier ownership plans are historical context. Their ship-switching proposals and distributed ownership guards do not override the settled constraints above.

## Starting point for the next discussion

Refine the death and respawn transition table first. Then decide where the player-or-agent guarantee applies, including replicas and temporary waiting phases. Use those decisions to establish construction and readiness guarantees before reducing consumer checks. Keep ship transfer deferred and do not add ownership-conflict checks outside its service.
