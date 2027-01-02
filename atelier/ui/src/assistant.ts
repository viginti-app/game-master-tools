import { send } from './api';
import { MENTION, readMentionName } from './text';
import { t } from './i18n';

/** An application that was let in. */
export interface Access {
  id: string;
  name: string;
  createdAt: string;
  lastUsedAt: string;
}

export interface AssistantState {
  /** Null while the port is closed. */
  address: string | null;
  path: string;
  accesses: Access[];
}

type Value = string | number | boolean | null | Value[] | { [name: string]: Value };
type Values = Record<string, Value>;

export interface Change {
  id: string;
  at: string;
  by: string;
  /** A media is either changed in the library, or taken from there into the campaign, which counts as created, or gone to another library. */
  kind: 'campaign' | 'lore' | 'session' | 'scene' | 'ambiance' | 'map' | 'item' | 'media' | 'media-left';
  documentId: string;
  name: string;
  created: boolean;
  undoneAt: string | null;
  /** Only the fields that changed. Empty for a new document. */
  before: Values;
  after: Values;
}

export const assistant = {
  read: () => send<AssistantState>('GET', '/api/assistant'),
  setAddress: (address: string) => send('PUT', '/api/assistant/address', { address }),
  newCode: () => send<{ code: string; expiresAt: string }>('POST', '/api/assistant/code'),
  close: (id: string) => send('DELETE', `/api/assistant/accesses/${id}`),
  changes: (campaignId: string) => send<Change[]>('GET', `/api/campaigns/${campaignId}/assistant-changes`),
  undo: (campaignId: string, id: string) => send('PUT', `/api/campaigns/${campaignId}/assistant-changes/${id}/undo`),
};

const SERIES_GAP = 30 * 60 * 1000;

/** Changes made in one go, so that they can be undone together. They come the latest first, and stay so. */
export function seriesOf(changes: Change[]): Change[][] {
  const series: Change[][] = [];
  for (const change of changes) {
    const previous = series.at(-1)?.at(-1);
    if (previous && previous.by === change.by && Date.parse(previous.at) - Date.parse(change.at) < SERIES_GAP) series.at(-1)!.push(change);
    else series.push([change]);
  }
  return series;
}

/** As the sheets call them, in their order. */
const FIELDS: [string, string][] = [
  ['name', t`Nom`],
  ['type', t`Type`],
  ['shape', t`Déroulement`],
  ['text', t`Texte`],
  ['acting', t`Comment le jouer`],
  ['rolls', t`Jets utiles`],
  ['truth', t`Ce qui se passe vraiment`],
  ['knownToPlayers', t`Ce que les joueurs savent`],
  ['intention', t`Intention`],
  ['reminders', t`À ne pas oublier`],
  ['loreIds', t`Fiches utiles ici`],
  ['nextIds', t`De là, les joueurs peuvent aller à`],
  ['kind', t`Type`],
  ['tags', t`Mots-clés`],
  ['games', t`Bibliothèque commune`],
  ['coverId', t`Couverture`],
  ['imageIds', t`Images`],
  ['pawnId', t`Pion sur les cartes`],
  ['imageId', t`Image`],
  ['mapId', t`Carte`],
  ['ambianceId', t`Ambiance`],
  ['music', t`Musique`],
  ['backgrounds', t`Fonds sonores`],
  ['effectIds', t`Effets`],
  ['light', t`Lumière`],
  ['general', t`Ambiance générale`],
  ['columns', t`Colonnes`],
  ['rows', t`Lignes`],
  ['covered', t`Cachée au départ`],
  ['cellSize', t`Taille d’une case`],
  ['unit', t`Unité`],
  ['blocking', t`Bloque le passage`],
];

/** The names of the code, as the server keeps them. */
const WORDS: Record<string, string> = {
  Place: t`Lieu`,
  Npc: t`PNJ`,
  Group: t`Groupe`,
  Secret: t`Secret`,
  Thread: t`Un fil : les scènes se suivent`,
  Map: t`Un plan : les joueurs choisissent`,
  Image: t`Image`,
  Music: t`Musique`,
  Background: t`Fond sonore`,
  Effect: t`Effet`,
  Keep: t`Garder la musique en cours`,
  Silence: t`Silence`,
  Fixed: t`Fixe`,
  Candle: t`Bougie`,
  Flames: t`Flammes`,
  Storm: t`Orage`,
  Breathing: t`Respiration`,
  Water: t`Eau`,
};

const mentions = new RegExp(MENTION, 'g');

/** The fields that hold the ids of other documents, or of images and sounds. */
const LINKS = ['loreIds', 'nextIds', 'coverId', 'imageIds', 'pawnId', 'imageId', 'mapId', 'ambianceId', 'effectIds', 'games'];

function textOf(field: string, value: Value | undefined, nameOf: (id: string) => string): string {
  if (value == null) return '';
  if (Array.isArray(value)) return value.map((one) => textOf(field, one, nameOf)).join(field === 'shape' ? '\n' : ', ');
  if (typeof value === 'object') {
    // A sound with its volume, or the light: its colours, its movement and its power.
    const { mode, mediaId, volume, color, color2, color3, movement, power } = value;
    if (color) return [color, color2, color3, WORDS[String(movement)], `${power} %`].filter(Boolean).join(', ');
    return mediaId ? t`${nameOf(String(mediaId))} (${volume} %)` : (WORDS[String(mode)] ?? '');
  }
  if (typeof value === 'boolean') {
    if (field === 'knownToPlayers') return value ? t`Connu des joueurs` : t`Inconnu des joueurs`;
    return value ? t`Oui` : t`Non`;
  }
  const text = String(value);
  if (LINKS.includes(field)) return nameOf(text);
  if (field === 'type' || field === 'shape' || field === 'kind') return WORDS[text] ?? text;
  return text.replace(mentions, (_, name: string) => `@${readMentionName(name)}`);
}

/** What changed, field by field. A new document only shows what it holds. */
export const fieldsOf = (change: Change, nameOf: (id: string) => string) =>
  FIELDS.filter(([field]) => field in change.after)
    .map(([field, label]) => ({
      field,
      label,
      before: textOf(field, change.before[field], nameOf),
      after: textOf(field, change.after[field], nameOf),
    }))
    .filter(({ field, before, after }) => (change.created ? after !== '' && field !== 'name' && change.after[field] !== false : before !== after));
