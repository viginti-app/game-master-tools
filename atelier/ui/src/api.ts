import { language, t } from './i18n';

export interface Versioned {
  id: string;
  version: number;
  name: string;
  updatedAt: string;
}

/** A text of a pack, in each language. */
export interface LocalText {
  fr: string;
  en: string;
}

/** A pack, as the lists show it. */
export interface GameSystem {
  id: string;
  name: LocalText;
  version: number;
  builtIn: boolean;
  /** Whether removing it gives the one of Viginti back. */
  replaces: boolean;
  /** How many use it. */
  campaigns: number;
}

export interface Campaign extends Versioned {
  /** The id of a game system. */
  game: string;
  text: string;
  /** The image of its cover, among its medias. */
  coverId?: string | null;
}

export type LoreType = 'lieu' | 'pnj' | 'groupe' | 'secret';

export interface LoreEntry extends Versioned {
  campaignId: string;
  type: LoreType;
  text: string;
  knownToPlayers: boolean;
  acting: string;
  rolls: string;
  /** Among the medias of the campaign. */
  imageIds: string[];
  /** The one of them that stands for it on the maps. */
  pawnId: string | null;
}

/** In a campaign, shared by the campaigns of its game, or in neither yet. */
export type MediaShelf = 'campaign' | 'common' | 'unsorted';

/** The library of a campaign, or the common one of a game. */
export type MediaLibrary = { campaignId: string } | { game: string };

export type MediaKind = 'image' | 'musique' | 'fond' | 'effet';

export interface Media extends Versioned {
  kind: MediaKind;
  tags: string[];
  /** The game systems whose common library holds it. */
  games: string[];
  /** Null when the file is no longer in the library. */
  path: string | null;
  size: number;
}

export interface AmbianceLight {
  color: string;
  /** null or absent without it. There is no third colour without a second one. */
  color2?: string | null;
  color3?: string | null;
  power: number;
  movement: LightMovement;
}

export type LightMovement = 'fixe' | 'bougie' | 'flammes' | 'orage' | 'respiration' | 'eau';

export interface Ambiance extends Versioned {
  campaignId: string;
  music: { mode: 'garder' | 'silence' | 'jouer'; mediaId: string | null; volume: number };
  backgrounds: { mediaId: string; volume: number }[];
  effectIds: string[];
  light: AmbianceLight | null;
  general: boolean;
}

export interface Session extends Versioned {
  campaignId: string;
  /** As 2027-01-09. */
  date: string | null;
  /** A thread of scenes, or a map where the players choose their way. */
  shape: 'fil' | 'plan';
  truth: string;
  knownToPlayers: string;
  intention: string;
  position: number;
}

export interface Scene extends Versioned {
  campaignId: string;
  /** Null for a generic step, offered in every session. */
  sessionId: string | null;
  text: string;
  reminders: string;
  ambianceId: string | null;
  imageId: string | null;
  mapId: string | null;
  loreIds: string[];
  nextIds: string[];
  position: number;
}

/** From 0 to 1 across the map, so that nothing moves over the picture when the grid changes. */
export interface MapPoint {
  x: number;
  y: number;
}

export interface MapRoom extends MapPoint {
  id: string;
  name: string;
  width: number;
  height: number;
  /** Whether the players see it from the start. */
  visible: boolean;
}

/** Its point is the top left corner of its cell. */
export interface MapToken extends MapPoint {
  id: string;
  name: string;
  /** The entry of the lore that it stands for. */
  entryId?: string | null;
  /** Whether the players miss it at first, even in a room that they see. */
  hidden?: boolean;
}

/** A table, a lamp, a chest: described once in the campaign, then laid on its maps as often as needed. */
export interface MapItem extends Versioned {
  campaignId: string;
  /** The cells it takes, row by row: ['##', '#.'] for a corner. */
  shape: string[];
  /** Null for a plain drawing of its shape. */
  imageId: string | null;
  /** Whether nobody can stand there. */
  blocking: boolean;
}

/** Its point is the top left corner of the cells it takes once turned. */
export interface PlacedItem extends MapPoint {
  id: string;
  itemId: string;
  /** Quarters of a turn, clockwise, from 0 to 3. */
  turns: number;
  hidden: boolean;
}

export interface GameMap extends Versioned {
  campaignId: string;
  /** Null for a plain plan. */
  imageId: string | null;
  columns: number;
  rows: number;
  rooms: MapRoom[];
  start: MapPoint;
  tokens: MapToken[];
  /** The last ones lie above the others. */
  items: PlacedItem[];
  /** Whether a map without rooms starts hidden, for the game master to reveal by hand. */
  covered: boolean;
  /** The length of the side of a cell, or 0 when distances are told in cells. */
  cellSize: number;
  unit: string;
  /** What an imported map came with. The page only counts them. */
  walls: { points: MapPoint[]; object: boolean }[];
  doors: { from: MapPoint; to: MapPoint; closed: boolean }[];
  lights: (MapPoint & { range: number; intensity: number; color: string; shadows: boolean })[];
}

export interface LibraryStatus {
  state: 'reading' | 'ready' | 'missing' | 'failed';
  done: number;
  total: number;
  unreadable: number;
}

export class HttpError extends Error {
  constructor(
    readonly status: number,
    readonly body: unknown,
  ) {
    super(`HTTP ${status}`);
  }
}

export async function send<T>(method: string, address: string, body?: object): Promise<T> {
  const isFile = body instanceof Blob;
  const answer = await fetch(address, {
    method,
    headers: { 'Accept-Language': language, ...(body && !isFile && { 'Content-Type': 'application/json' }) },
    body: isFile ? body : body && JSON.stringify(body),
  });
  const text = await answer.text();
  const isJson = answer.headers.get('Content-Type')?.includes('json');
  const content: unknown = isJson && text ? JSON.parse(text) : text;
  if (!answer.ok) throw new HttpError(answer.status, content);
  return content as T;
}

/** The server side of a collection of documents that are edited in place. */
export interface Collection<T extends Versioned> {
  list(): Promise<T[]>;
  create(body: object): Promise<T>;
  save(document: T): Promise<T>;
  remove(id: string): Promise<unknown>;
  restore(id: string): Promise<T>;
}

export const collectionAt = <T extends Versioned>(address: string): Collection<T> => ({
  list: () => send('GET', address),
  create: (body) => send('POST', address, body),
  save: (document) => send('PUT', `${address}/${document.id}`, document),
  remove: (id) => send('DELETE', `${address}/${id}`),
  restore: (id) => send('PUT', `${address}/${id}/restore`),
});

export const fileAddress = (id: string) => `/api/media/${id}/file`;
export const thumbnailAddress = (id: string) => `/api/media/${id}/thumbnail`;

export const library = {
  /** What the campaign can take from: its own library, the common one of its game, and the unsorted files. */
  search: (campaignId: string, query: string, kind: MediaKind | null, skip: number, shelf?: MediaShelf) =>
    send<{ total: number; items: Media[] }>(
      'GET',
      `/api/media?${new URLSearchParams({ campaign: campaignId, search: query, type: kind ?? '', skip: String(skip), shelf: shelf ?? '' })}`,
    ),
  /** Without a library to leave, it is a copy: the same file is then in both. */
  transfer: (ids: string[], to: MediaLibrary, from?: MediaLibrary) =>
    send<{ medias: Media[]; kept: string[] }>('POST', '/api/media/transfers', { ids, to, from }),
  shareUnsorted: (game: string, query: string, kind: MediaKind | null) =>
    send('PUT', `/api/media/unsorted/${game}?${new URLSearchParams({ search: query, type: kind ?? '' })}`),
  status: () => send<LibraryStatus>('GET', '/api/media/status'),
  readFolder: () => send('PUT', '/api/media/scan'),
  /** With a game, it goes to its common library. */
  upload: (file: File, kind: MediaKind, game?: string) =>
    send<Media>('PUT', `/api/media/files/${encodeURIComponent(file.name)}?${new URLSearchParams({ type: kind, ...(game && { game }) })}`, file),
};

/** A campaign file received by the server, which waits for a decision. */
export interface WaitingImport {
  id: string;
  name: string;
  exportedAt: string;
  sessions: number;
  lore: number;
  medias: number;
  /** The campaign already here that would be replaced, if any. */
  existing: Campaign | null;
}

export const exchange = {
  exportAddress: (campaignId: string) => `/api/campaigns/${campaignId}/export`,
  receive: (file: File) => send<WaitingImport>('POST', '/api/imports', file),
  accept: (id: string, asCopy: boolean) => send<{ campaignId: string }>('PUT', `/api/imports/${id}`, { asCopy }),
  cancel: (id: string) => send('DELETE', `/api/imports/${id}`),
};

/** A name that is the same in every language is sent as a single text. */
type SentName<T> = Omit<T, 'name'> & { name: LocalText | string };
const withName = <T extends { name: LocalText }>(sent: SentName<T>) =>
  ({ ...sent, name: typeof sent.name === 'string' ? { fr: sent.name, en: sent.name } : sent.name }) as T;

export const systems = {
  list: async () => (await send<SentName<GameSystem>[]>('GET', '/api/systems')).map(withName<GameSystem>),
  import: async (file: File) =>
    withName<Pick<GameSystem, 'id' | 'name' | 'version'>>(await send('POST', '/api/systems', file)),
  remove: (id: string) => send('DELETE', `/api/systems/${id}`),
  fileAddress: (id: string) => `/api/systems/${id}/file`,
};

export type BookKind = 'rules' | 'companion';

/** A PDF of a game system. */
export interface Book extends Versioned {
  game: string;
  kind: BookKind;
  visibleToPlayers: boolean;
  /** Null when they could not be counted. */
  pages: number | null;
  /** False for scanned pages. */
  searchable: boolean;
  size: number;
  path: string;
  /** Whether its file is no longer in the library. */
  missing: boolean;
}

export const bookAddress = (id: string) => `/api/books/${id}/file`;

export const uploadBook = async (file: File, game: string) => {
  // Said before sending a hundred megabytes for nothing.
  if (!file.name.toLowerCase().endsWith('.pdf')) throw new HttpError(400, t`ce n’est pas un PDF.`);
  return send<Book>('PUT', `/api/books/files/${game}/${encodeURIComponent(file.name)}`, file);
};

/** A map exported by Dungeondraft and others, with its picture inside. */
export const importMap = (campaignId: string, file: File) =>
  send<GameMap>('POST', `/api/campaigns/${campaignId}/maps/import?${new URLSearchParams({ name: file.name })}`, file);

export const campaignMedias = {
  list: (campaignId: string) => send<Media[]>('GET', `/api/campaigns/${campaignId}/media`),
  add: (campaignId: string, id: string) => send('PUT', `/api/campaigns/${campaignId}/media/${id}`),
  remove: (campaignId: string, id: string) => send('DELETE', `/api/campaigns/${campaignId}/media/${id}`),
};
