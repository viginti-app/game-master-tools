import { useCallback, useEffect, useState } from 'react';
import { campaignMedias, type Media } from './api';
import { useStore, type Entry } from './documentStore';
import { medias } from './stores';

export interface CampaignMedias {
  campaignId: string;
  loading: 'waiting' | 'ready' | 'failed';
  entries: Entry<Media>[];
  has: (id: string) => boolean;
  add: (media: Media) => Promise<void>;
  remove: (id: string) => Promise<void>;
  refresh: () => Promise<void>;
}

/** The library of the campaign: its own images and sounds, and those taken from the common one. */
export function useCampaignMedias(campaignId: string): CampaignMedias {
  const { entries } = useStore(medias);
  const [ids, setIds] = useState<string[]>([]);
  const [loading, setLoading] = useState<CampaignMedias['loading']>('waiting');

  const refresh = useCallback(async () => {
    try {
      const list = await campaignMedias.list(campaignId);
      medias.absorb(list);
      setIds(list.map((media) => media.id));
      setLoading('ready');
    } catch {
      setLoading((current) => (current === 'ready' ? current : 'failed'));
    }
  }, [campaignId]);

  useEffect(() => {
    void refresh();
    window.addEventListener('focus', refresh);
    return () => window.removeEventListener('focus', refresh);
  }, [refresh]);

  const taken = new Set(ids);
  return {
    campaignId,
    loading,
    entries: entries.filter((entry) => taken.has(entry.document.id)),
    has: (id) => taken.has(id),
    add: async (media) => {
      await campaignMedias.add(campaignId, media.id);
      medias.absorb([media]);
      setIds((current) => [...current.filter((id) => id !== media.id), media.id]);
    },
    remove: async (id) => {
      await campaignMedias.remove(campaignId, id);
      setIds((current) => current.filter((other) => other !== id));
    },
    refresh,
  };
}
