import { collectionAt, type Ambiance, type Book, type Campaign, type GameMap, type MapItem, type LoreEntry, type Media, type Scene, type Session, type Versioned } from './api';
import { DocumentStore } from './documentStore';

export const campaigns = new DocumentStore<Campaign>(collectionAt('/api/campaigns'));

/** Only the medias seen so far: the library is too large to be loaded whole. */
export const medias = new DocumentStore<Media>(collectionAt('/api/media'));

/** Those of every game system: there are only a few. */
export const books = new DocumentStore<Book>(collectionAt('/api/books'));

/** One store per campaign. It stays in memory, so that a save in progress can finish. */
function perCampaign<T extends Versioned>(name: string) {
  const stores = new Map<string, DocumentStore<T>>();
  const of = (campaignId: string) => {
    let store = stores.get(campaignId);
    if (!store) {
      store = new DocumentStore<T>(collectionAt(`/api/campaigns/${campaignId}/${name}`));
      stores.set(campaignId, store);
    }
    return store;
  };
  return { of, all: () => [...stores.values()] };
}

const lore = perCampaign<LoreEntry>('lore');
const ambiances = perCampaign<Ambiance>('ambiances');
const sessions = perCampaign<Session>('sessions');
const scenes = perCampaign<Scene>('scenes');
const maps = perCampaign<GameMap>('maps');
const mapItems = perCampaign<MapItem>('map-items');

export const loreOf = lore.of;
export const ambiancesOf = ambiances.of;
export const sessionsOf = sessions.of;
export const scenesOf = scenes.of;
export const mapsOf = maps.of;
export const mapItemsOf = mapItems.of;

const refreshed = () => [campaigns, books, ...lore.all(), ...ambiances.all(), ...sessions.all(), ...scenes.all(), ...maps.all(), ...mapItems.all()];
const all = () => [...refreshed(), medias];

export const refreshAll = () => refreshed().forEach((store) => void store.refresh());
export const flushAll = () => Promise.all(all().map((store) => store.flush()));
export const hasUnsavedWork = () =>
  all().some((store) => store.getSnapshot().entries.some((entry) => entry.status !== 'saved'));
