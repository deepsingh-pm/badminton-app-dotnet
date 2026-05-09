// One-to-one TypeScript mirror of the C# domain records in
// BadmintonTournament.Server/Persistence/Models.cs. Property names and
// shapes match the camelCase JSON the .NET server produces / accepts.
//
// Discriminated string-literal unions (`stage`, `type`, etc.) are pinned to
// the values the server actually emits — keep these in sync if a new stage
// or tournament type is introduced server-side.

export type MatchStage = 'group' | 'knockout' | 'dayMatch';
export type TournamentType = 'tournament' | 'dayMatch';
export type RoundCode = 'QF' | 'SF' | 'F';
export type GameWinner = 'teamA' | 'teamB' | null;

export interface Country {
  code: string;
  name: string;
}

export interface Rules {
  pointsToWin: number;
  pointsCap: number;
  gamesToWin: number;
}

export interface Player {
  id: string;
  name: string;
  country: Country | null;
  photo: string;
  createdAt: string | null;
}

export interface Game {
  scoreA: number;
  scoreB: number;
  winner: GameWinner;
  // Per-game pre-rally service log: servers[i] is the playerId who served
  // before the (i+1)-th rally of this game. Length tracks scoreA + scoreB.
  // Always present on the wire (server emits []), but optional here so
  // client code that constructs partial Games during edits doesn't have
  // to re-state the empty default.
  servers?: string[];
  // Per-rally scoring log: scorers[i] is the side ('A'/'B') that scored
  // the (i+1)-th rally of this game. Same length contract as servers[]
  // — together they pin "who served" + "who scored" for every rally so
  // undo can reverse exactly the right side without inferring from final
  // score (which is wrong whenever service flipped on the rally being
  // undone). Optional on the wire for backwards compatibility — pre-fix
  // matches arrive with no scorers field; ScoringScreen.undoPoint
  // reconstructs missing entries from servers + servingPlayerId.
  scorers?: ('A' | 'B')[];
}

export interface CurrentGame {
  index: number;
  scoreA: number;
  scoreB: number;
}

// The expanded player snapshot embedded in a Match's teamA/teamB.players.
// Distinct from the top-level roster `Player` — no createdAt field.
export interface TeamPlayer {
  id: string;
  name: string;
  country: Country | null;
  photo: string;
}

export interface MatchTeam {
  id: string;
  label: string | null;
  seed: number | null;
  players: TeamPlayer[];
}

export interface Match {
  id: string;
  tournamentId: string;
  tournamentName: string | null;
  stage: MatchStage;
  stageLabel: string | null;
  teamA: MatchTeam | null;
  teamB: MatchTeam | null;
  games: Game[];
  currentGame: CurrentGame;
  gamesWonA: number;
  gamesWonB: number;
  complete: boolean;
  winnerTeamId: string | null;
  winnerLabel: string | null;
  // Service tracking — playerId of the next rally's server, or null if
  // not picked yet (start of match, or right after a game completed).
  servingPlayerId: string | null;
  createdAt: number;
  updatedAt: number;
  // Conditionally present (the server omits them when null) — typed as
  // optional so consumers must guard with a presence check.
  groupId?: string;
  round?: RoundCode;
  slot?: number;
}

export interface Team {
  id: string;
  seed: number | null;
  label: string;
  playerIds: string[];
  playerNames: string[];
}

export interface Bracket {
  rounds: RoundCode[];
  matchIdsByRound: Record<RoundCode | string, string[]>;
}

export interface Champion {
  teamId: string;
  label: string;
}

export interface Tournament {
  id: string;
  name: string;
  type: TournamentType;
  format: string | null;
  status: string | null;
  rules: Rules;
  teams: Team[];
  createdAt: number | null;
  updatedAt: number | null;
  // Conditional — present only on non-dayMatch tournaments / once knockout starts.
  teamCount?: number;
  groupIds?: string[];
  bracket?: Bracket;
  matchIds: string[];
  champion?: Champion;
}

export interface Group {
  id: string;
  tournamentId: string;
  name: string;
  index: number;
  teamIds: string[];
  matchIds: string[];
}

export interface Meta {
  version: number;
  updatedAt: string | null;
  defaults: Rules;
}

export interface Live {
  currentMatchId: string | null;
  nextMatchId: string | null;
}

export interface MasterState {
  meta: Meta;
  live: Live;
  players: Record<string, Player>;
  tournaments: Record<string, Tournament>;
  groups: Record<string, Group>;
  matches: Record<string, Match>;
}

// ---------- /api/config ----------

export interface FlagsConfig {
  wasp3dPath: string;
  filenameKey: 'name' | 'code';
  extension: string;
}

export interface AssetsConfig {
  flags: FlagsConfig;
}

export interface AppConfig {
  outputDirectory: string;
  masterFilename: string;
  masterPath: string;
  assets: AssetsConfig;
}

// ---------- /api/live ----------

// Same shape with or without `?ids=1` — the expanded fields are simply
// absent when the caller asks for ids only.
export interface LiveResponse extends Live {
  currentMatch?: Match | null;
  nextMatch?: Match | null;
}

// ---------- request bodies ----------

// Thin match input the server expands via Precompute. Fields mirror
// MatchInput in Persistence/MatchPrecompute.cs.
export interface MatchInputBody {
  id?: string;
  tournamentId?: string;
  tournamentName?: string;
  stage?: MatchStage;
  teamAId?: string;
  teamBId?: string;
  teamALabel?: string;
  teamBLabel?: string;
  games?: { scoreA: number; scoreB: number; servers?: string[]; scorers?: ('A' | 'B')[] }[];
  groupId?: string;
  round?: RoundCode;
  slot?: number;
  servingPlayerId?: string | null;
  createdAt?: number;
  updatedAt?: number;
}

// Tournament shape accepted by PUT /api/tournament/:id. Server will recompute
// matchIds from groups+bracket on save, so it's allowed to be omitted.
export interface TournamentInputBody {
  id: string;
  name: string;
  type: TournamentType;
  format?: string | null;
  status?: string | null;
  rules: Rules;
  teams: Team[];
  createdAt?: number | null;
  updatedAt?: number | null;
  teamCount?: number;
  groupIds?: string[];
  bracket?: Bracket;
  matchIds?: string[];
  champion?: Champion;
}

export interface PutTournamentBody {
  tournament: TournamentInputBody;
  groups?: Record<string, Group>;
  matches?: Record<string, MatchInputBody>;
  newPlayers?: Player[];
}

export interface PutPlayerBody {
  name: string;
  country?: Country | null;
  photo?: string;
  createdAt?: string;
}

// ---------- Wasp3D view payloads ----------

export interface WaspViewGame {
  scoreA: number;
  scoreB: number;
  winner: GameWinner;
}

// Trimmed wasp view shapes — see WaspViews.cs canonical schema header.
// flagPath is the wasp3d Windows file path; country is the ISO-2 code.
// countryName/flagURL/playersText/photo were dropped because they were
// either duplicates of flagPath or trivially derivable from another field.

export interface WaspViewPlayer {
  id: string;
  name: string;
  flagPath: string;
}

export interface WaspViewTeam {
  label: string;
  seed: number | null;
  country: string;       // ISO-2 code, "" when team is mixed-country
  flagPath: string;      // "" when team is mixed-country
  players: WaspViewPlayer[];
}

export type WaspMatchStatus = 'live' | 'complete' | 'scheduled' | 'none' | 'unknown';

export interface WaspCurrentMatch {
  exists: boolean;
  matchId: string | null;
  tournamentId?: string;
  tournamentName: string;
  stage?: MatchStage;
  stageLabel: string;
  status: WaspMatchStatus;
  teamA: WaspViewTeam;
  teamB: WaspViewTeam;
  game1: WaspViewGame;
  game2: WaspViewGame;
  game3: WaspViewGame;
  currentGameIndex: number;
  currentGameNumber: number;
  currentScoreA: number;
  currentScoreB: number;
  gamesWonA: number;
  gamesWonB: number;
  complete: boolean;
  winnerLabel: string;
  winnerSide: 'A' | 'B' | null;
  // Service tracking — empty strings when no server is set; servingTeamId
  // is "A"/"B" when a player from one of the teams is serving.
  servingPlayerId: string;
  servingTeamId: '' | 'A' | 'B';
  servingPlayerName: string;
  updatedAt: string | null;
}

export interface WaspUpcomingMatch {
  matchId: string;
  tournamentId: string;
  tournamentName: string;
  stage: MatchStage;
  stageLabel: string;
  teamALabel: string;
  teamACountry: string;
  teamAFlagPath: string;
  teamASeed: number | null;
  teamBLabel: string;
  teamBCountry: string;
  teamBFlagPath: string;
  teamBSeed: number | null;
}

export interface WaspUpcoming {
  count: number;
  matches: WaspUpcomingMatch[];
}

export interface WaspBracketMatch {
  matchId: string;
  stageLabel: string;
  slot: number | null;
  status: WaspMatchStatus;
  teamALabel: string;
  teamACountry: string;
  teamAFlagPath: string;
  teamASeed: number | null;
  teamBLabel: string;
  teamBCountry: string;
  teamBFlagPath: string;
  teamBSeed: number | null;
  score: string;
  game1: { scoreA: number; scoreB: number };
  game2: { scoreA: number; scoreB: number };
  game3: { scoreA: number; scoreB: number };
  gamesWonA: number;
  gamesWonB: number;
  complete: boolean;
  winnerLabel: string;
  winnerSide: 'A' | 'B' | null;
}

export interface WaspBracketRound {
  roundCode: RoundCode | string;
  roundLabel: string;
  matches: WaspBracketMatch[];
}

export interface WaspBracket {
  tournamentId: string;
  tournamentName: string;
  status: string;
  hasKnockout: boolean;
  rounds: WaspBracketRound[];
}

// Standings rows use the abbreviated keys the .NET server emits via
// Dictionary<string, object?> (P/W/L/GF/GA/GD/PF/PA/PD).
export interface WaspStandingsRow {
  rank: number;
  teamLabel: string;
  teamCountry: string;
  teamFlagPath: string;
  P: number;
  W: number;
  L: number;
  GF: number;
  GA: number;
  GD: number;
  PF: number;
  PA: number;
  PD: number;
}

export interface WaspStandings {
  groupId: string;
  groupName: string;
  tournamentId: string;
  tournamentName: string;
  rows: WaspStandingsRow[];
}

export interface WaspPlayerRecentMatch {
  matchId: string;
  tournamentName: string;
  stageLabel: string;
  opponentLabel: string;
  opponentCountry: string;
  opponentFlagPath: string;
  result: 'W' | 'L';
  score: string;
  completedAt: string | null;
}

export interface WaspPlayer {
  playerId: string;
  name: string;
  country: string;
  flagPath: string;
  photo: string;
  stats: {
    matchesPlayed: number;
    matchesWon: number;
    matchesLost: number;
    winRate: number;
    gamesWon: number;
    gamesLost: number;
    pointsScored: number;
    pointsConceded: number;
  };
  recentMatches: WaspPlayerRecentMatch[];
}
