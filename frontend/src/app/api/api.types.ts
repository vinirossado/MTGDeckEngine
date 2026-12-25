// Mirror of the API's response shapes. Kept hand-written and small —
// nothing in here that the API doesn't actually return today.

export interface CardRecommendation {
  oracleId: string;
  name: string;
  category: string | null;
  inclusionPct: number | null;
  synergyScore: number | null;
  priceEur: number | null;
  topCutAppearances: number | null;
  imageUrl: string | null;
  typeLine?: string | null;
  colorIdentity?: string | null;
  tournamentWins?: number | null;
  tournamentLosses?: number | null;
  tournamentGames?: number | null;
  winRate?: number | null;
}

export interface CommanderMeta {
  commanderSlug: string;
  tournamentEntryCount: number;
  topCutCount: number;
  winRate: number | null;
  conversionRate: number | null;
  metaShare: number | null;
  top4DeckCount: number;
  top16DeckCount: number;
  latestTopCutDate: string | null;
  source: 'None' | 'EdhTop16Aggregate' | 'DerivedFromEntries';
}

export interface DeckBracket {
  level: number;
  label: string;
  gameChangerCount: number;
  gameChangersFound: string[];
  hasMassLandDenial: boolean;
  hasExtraTurns: boolean;
  reasons: string[];
  isEstimate: boolean;
}

export interface BudgetDeck {
  commanderSlug: string;
  totalPriceEur: number;
  cardCount: number;
  cards: CardRecommendation[];
  bracket: DeckBracket | null;
  commanderName?: string | null;
  themes?: string[] | null;
  themeMatchCount?: number | null;
  themeCandidateCount?: number | null;
}

export interface CommanderSummary {
  commanderSlug: string;
  name: string;
  tournamentEntryCount: number;
  topCutCount: number;
}

export interface FormatSummary {
  format: string;
  tournamentCount: number;
  deckCount: number;
  entryCount: number;
}

export interface FormatMeta {
  format: string;
  tournamentCount: number;
  deckCount: number;
  entryCount: number;
  top4DeckCount: number;
  top16DeckCount: number;
  latestTournamentDate: string | null;
}

export interface FormatStaple {
  oracleId: string;
  name: string;
  priceEur: number | null;
  deckCount: number;
  imageUrl: string | null;
}

export interface IngestSummary {
  commanderSlug: string;
  edhrecIngested: boolean;
  edhTop16Ingested: boolean;
  durationMs: number;
  error: string | null;
}

export type RecommendationSource = 'Edhrec' | 'Tournament' | 'All';

export interface RecommendationFilters {
  maxPriceEur?: number;
  minInclusion?: number;
  minSynergy?: number;
  excludeLands?: boolean;
  excludeBasicLands?: boolean;
  maxPlacement?: number;
  minTopCutAppearances?: number;
  source?: RecommendationSource;
  limit?: number;
}

export interface SavedDeckSummary {
  id: string;
  name: string;
  commanderSlug: string;
  totalPriceEur: number;
  cardCount: number;
  savedAt: string;
  bracketLevel: number | null;
  bracketLabel: string | null;
  budgetEur: number | null;
  /** Null for decks saved before the display name was stored. */
  commanderName: string | null;
}

export interface SavedDeck {
  id: string;
  name: string;
  commanderSlug: string;
  totalPriceEur: number;
  cardCount: number;
  savedAt: string;
  cards: CardRecommendation[];
  bracket: DeckBracket | null;
  notes: string | null;
  budgetEur: number | null;
  commanderName: string | null;
}

export interface BuildAndSaveRequest {
  commanderSlug: string;
  totalBudgetEur: number;
  maxBracket?: number | null;
  maxCardPriceEur?: number | null;
  minSynergy?: number | null;
  name?: string | null;
  notes?: string | null;
}

export interface CommanderPick {
  commanderSlug: string;
  name: string;
  deckCount: number;
  tournamentWins: number;
  tournamentLosses: number;
  winRate: number | null;
  adjustedWinRate: number;
  topCutCount: number;
  minDeckPriceEur: number | null;
  avgDeckPriceEur: number | null;
  maxGameChangers: number;
  estimatedBracket: number;
  imageUrl: string | null;
}

export interface DeckBuildQuotas {
  lands: number;
  ramp: number;
  draw: number;
  removal: number;
  creatures: number;
  other: number;
}

export interface DeckOption {
  bracket: number;
  bracketLabel: string;
  requestedBracket: number;
  strategyKey: string;
  strategyName: string;
  strategyDescription: string;
  totalPriceEur: number;
  cardCount: number;
  score: number;
  quotas: DeckBuildQuotas;
  themeMatchCount: number | null;
  themeCandidateCount: number | null;
  commanderName: string | null;
  cards: CardRecommendation[];
  bracketDetail: DeckBracket | null;
}

// ---- deck primer: the navigable view of a deck ----

export type CardRole = 'Land' | 'Ramp' | 'Draw' | 'Removal' | 'Creature' | 'Other';

export type GameChangerCategory =
  | 'Disruption' | 'Tutors' | 'ResourceAdvantage' | 'PermanentFastMana' | 'ComboPieces';

export interface PrimerCard {
  name: string;
  oracleId: string | null;
  quantity: number;
  isCommander: boolean;
  priceEur: number | null;
  manaValue: number | null;
  typeLine: string | null;
  oracleText: string | null;
  imageUrl: string | null;
  role: CardRole;
  isGameChanger: boolean;
  gameChangerCategory: GameChangerCategory | null;
  isReserved: boolean;
  /** Combos this card belongs to. Precomputed server-side. */
  comboIds: string[];
}

export interface PrimerCombo {
  id: string;
  source: 'Primer' | 'Spellbook';
  pieces: string[];
  text: string;
  section: string | null;
  /** Pieces the line names that the deck no longer contains. */
  missingPieces: string[];
  /** How to execute it, step by step. Spellbook combos only. */
  steps: string[];
  /** Conditions the steps assume — summoning sickness, a card in hand. */
  prerequisites: string | null;
}

/** A combo the deck is exactly one card short of. */
export interface ComboNearMiss {
  id: string;
  pieces: string[];
  missingCards: string[];
  produces: string[];
  steps: string[];
  prerequisites: string | null;
}

export interface PrimerLine {
  text: string;
  cards: string[];
  isListItem: boolean;
}

export interface PrimerSection {
  title: string;
  lines: PrimerLine[];
}

export interface DeckPrimerView {
  commanderName: string | null;
  commanderSlug: string | null;
  cardCount: number;
  totalPriceEur: number;
  cards: PrimerCard[];
  sections: PrimerSection[];
  combos: PrimerCombo[];
  nearMisses: ComboNearMiss[];
  unresolvedCards: string[];
  primerOrphans: string[];
  bracket: DeckBracket | null;
}

export interface SavePrimerRequest {
  name: string;
  deckList: string;
  primer?: string | null;
  commanderSlug?: string | null;
}

export interface DeckPrimerRequest {
  deckList: string;
  primer?: string | null;
  commanderSlug?: string | null;
}

// ---- fit: cards you already own, placed into a deck ----

export type FitVerdict =
  | 'Fits'
  | 'Unresolved'
  | 'OutOfColorIdentity'
  | 'Banned'
  | 'NotAPlayableCard'
  | 'AlreadyInDeck'
  | 'NoSlotLeft';

/** A decklist line as the engine resolved it. */
export interface DeckCardFact {
  name: string;
  quantity: number;
  isCommander: boolean;
  resolved: boolean;
  priceEur: number | null;
  typeLine: string | null;
  oracleText: string | null;
  manaValue: number | null;
  role: CardRole;
  isGameChanger: boolean;
  isReserved: boolean;
}

export interface FittedCard {
  card: DeckCardFact;
  /** The slot it would take — the deck card whose job it covers best. */
  replaces: DeckCardFact;
  /**
   * How much of that card's job it covers. NOT a claim that it is better: the
   * card already in the slot scores higher against itself than anything else.
   */
  coverage: number;
  /** Function overlap with the deck as a whole, 0–1, independent of any slot. */
  deckFit: number;
  rationale: string[];
}

export interface MisfitCard {
  name: string;
  verdict: FitVerdict;
  reason: string;
}

export interface UnlockedCombo {
  pieces: string[];
  ownedPieces: string[];
  produces: string[];
  steps: string[];
  prerequisites: string | null;
}

export interface ComboUnlock {
  cardName: string;
  completes: UnlockedCombo[];
  oneCardAway: number;
}

export interface ComboPiece {
  cardName: string;
  inAssembled: number;
  inNearMiss: number;
}

export interface DeckFitRequest {
  deckList: string;
  ownedCards: string[];
  commanderSlug?: string | null;
  maxBracket?: number | null;
  primer?: string | null;
  savedDeckId?: string | null;
}

export interface DeckFitPlan {
  commanderName: string | null;
  commanderSlug: string | null;
  /** Ranked by coverage: which slot each card would take. */
  fits: FittedCard[];
  misfits: MisfitCard[];
  /** A second ordering, by what each card turns on. Not a tiebreak on fits. */
  unlocks: ComboUnlock[];
  addedPriceEur: number;
  removedPriceEur: number;
  bracketBefore: DeckBracket | null;
  bracketAfter: DeckBracket | null;
  protectedByPrimer: string[];
  protectedAsComboPiece: ComboPiece[];
  notes: string[];
}
