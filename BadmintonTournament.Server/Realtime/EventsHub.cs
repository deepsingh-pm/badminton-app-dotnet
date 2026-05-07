using Microsoft.AspNetCore.SignalR;

namespace BadmintonTournament.Server.Realtime;

// Replaces server.js's /api/events SSE channel. Clients only listen — there
// are no client-callable methods. Server pushes events from the persistence
// write paths via IHubContext<EventsHub>. Event names and payload shapes
// mirror server.js's broadcast() call sites verbatim:
//   live       -> { currentMatchId, nextMatchId }   (after tournament writes
//                                                    only when currentMatchId
//                                                    actually changed)
//   tournament -> { id, updatedAt }                 (after PUT /api/tournament)
//   deleted    -> { id }                            (after DELETE /api/tournament)
//   meta       -> { defaults }                      (after PUT /api/meta/defaults)
//   player     -> { id }                            (after PUT /api/player)
//   player     -> { id, deleted: true }             (after DELETE /api/player)
public sealed class EventsHub : Hub
{
}
