import { cardTypeOf, groupByType } from './card-types';

describe('cardTypeOf', () => {
  const card = (typeLine: string | null, isCommander = false) => ({ typeLine, isCommander });

  it('reads a plain type', () => {
    expect(cardTypeOf(card('Creature — Bird'))).toBe('Creature');
    expect(cardTypeOf(card('Instant'))).toBe('Instant');
    expect(cardTypeOf(card('Sorcery'))).toBe('Sorcery');
    expect(cardTypeOf(card('Artifact'))).toBe('Artifact');
    expect(cardTypeOf(card('Enchantment'))).toBe('Enchantment');
    expect(cardTypeOf(card('Legendary Planeswalker — Teferi'))).toBe('Planeswalker');
    expect(cardTypeOf(card('Battle — Siege'))).toBe('Battle');
    expect(cardTypeOf(card('Basic Land — Island'))).toBe('Land');
  });

  it('puts the commander in its own group whatever it is', () =>
    expect(cardTypeOf(card('Legendary Creature — Bird', true))).toBe('Commander'));

  // Types combine, and the order of the checks is the whole content of the
  // function. Each of these would land elsewhere under a different order.
  it('calls an artifact creature a creature', () =>
    expect(cardTypeOf(card('Artifact Creature — Golem'))).toBe('Creature'));

  it('calls a saga creature a creature', () =>
    expect(cardTypeOf(card('Enchantment Creature — Saga Bird'))).toBe('Creature'));

  it('calls a land creature a land', () =>
    // Dryad Arbor is a land drop first, and the land count is the number a
    // pilot checks before keeping a hand.
    expect(cardTypeOf(card('Land Creature — Forest Dryad'))).toBe('Land'));

  it('groups a double-faced card by its front face', () =>
    // The half you cast. Sidequest: Raise a Chocobo is an enchantment that
    // becomes a creature, and it is cast as an enchantment.
    expect(cardTypeOf(card('Enchantment // Creature — Bird'))).toBe('Enchantment'));

  it('calls a modal land on the back face by its front', () =>
    expect(cardTypeOf(card('Sorcery // Land'))).toBe('Sorcery'));

  it('does not match a type inside a subtype', () =>
    // "Scout" contains no type, but a word boundary is what stops
    // "Landwalk"-style text and subtypes from matching.
    expect(cardTypeOf(card('Creature — Bird Scout'))).toBe('Creature'));

  it('falls back when there is no type line at all', () => {
    expect(cardTypeOf(card(null))).toBe('Other');
    expect(cardTypeOf(card(''))).toBe('Other');
  });
});

describe('groupByType', () => {
  const c = (name: string, typeLine: string, isCommander = false) => ({ name, typeLine, isCommander });

  it('returns nothing for nothing', () => expect(groupByType([])).toEqual([]));

  it('orders groups the way a decklist is read, not alphabetically', () => {
    const groups = groupByType([
      c('Island', 'Basic Land — Island'),
      c('Sol Ring', 'Artifact'),
      c('Birds of Paradise', 'Creature — Bird'),
      c('Choco', 'Legendary Creature — Bird', true),
    ]);

    expect(groups.map((g) => g.type)).toEqual(['Commander', 'Creature', 'Artifact', 'Land']);
  });

  it('drops groups with nothing in them', () => {
    const groups = groupByType([c('Island', 'Basic Land — Island')]);

    expect(groups.length).toBe(1);
    expect(groups[0].cards.map((x) => x.name)).toEqual(['Island']);
  });

  it('keeps the input order inside a group', () =>
    // The caller has already sorted or filtered; re-sorting here would
    // silently override its ranking.
    expect(
      groupByType([
        c('Zebra', 'Creature — Zebra'),
        c('Aardvark', 'Creature — Aardvark'),
      ])[0].cards.map((x) => x.name),
    ).toEqual(['Zebra', 'Aardvark']));

  it('loses no card', () => {
    const cards = [
      c('Island', 'Basic Land — Island'),
      c('Sol Ring', 'Artifact'),
      c('Mystery', ''),
      c('Birds of Paradise', 'Creature — Bird'),
    ];

    expect(groupByType(cards).reduce((n, g) => n + g.cards.length, 0)).toBe(cards.length);
  });
});
