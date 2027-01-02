import { useState } from 'react';
import { Link } from 'wouter';
import type { Ambiance, Campaign, GameMap, LoreEntry, MapItem, Media, MediaKind, Scene } from './api';
import { soundsOf } from './ambianceSounds';
import { useAttempt } from './feedback';
import { KindFilter } from './KindFilter';
import { MediaSheet } from './MediaSheet';
import { MediaTable } from './MediaTable';
import { CheckedMedias, MediaPlace } from './MediaTransfer';
import { UploadZone } from './UploadZone';
import type { CampaignMedias } from './useCampaignMedias';
import { locale, t } from './i18n';

interface Props {
  root: string;
  campaign?: Campaign;
  medias: CampaignMedias;
  ambiances: Ambiance[];
  scenes: Scene[];
  maps: GameMap[];
  mapItems: MapItem[];
  lore: LoreEntry[];
}

export function CampaignMediaView({ root, campaign, medias, ambiances, scenes, maps, mapItems, lore }: Props) {
  const [kind, setKind] = useState<MediaKind | null>(null);
  const [openedId, setOpenedId] = useState<string | null>(null);
  const [checked, setChecked] = useState<ReadonlySet<string>>(new Set());
  const [report, setReport] = useState('');
  const [failed, attempt] = useAttempt();

  const usersOf = (media: Media) => [
    ...(campaign?.coverId === media.id ? [{ name: t`la couverture` }] : []),
    ...ambiances.filter((ambiance) => soundsOf(ambiance).has(media.id)),
    ...scenes.filter((scene) => scene.imageId === media.id),
    ...maps.filter((map) => map.imageId === media.id),
    ...mapItems.filter((item) => item.imageId === media.id),
    ...lore.filter((entry) => entry.imageIds.includes(media.id)),
  ];
  const visible = medias.entries
    .map((entry) => entry.document)
    .filter((media) => !kind || media.kind === kind)
    .sort((a, b) => a.name.localeCompare(b.name, locale, { numeric: true }));
  const checkedMedias = visible.filter((media) => checked.has(media.id));
  const transfer = {
    from: { campaignId: medias.campaignId },
    campaign: medias,
    onDone: (done: string) => {
      setReport(done);
      setChecked(new Set());
    },
  };
  const opened = medias.entries.find((entry) => entry.document.id === openedId);
  const isCommon = (media: Media) => !!campaign && media.games.includes(campaign.game);
  const openedUsers = opened ? usersOf(opened.document) : [];

  return (
    <main className="columns">
      <section className="wide" aria-label={t`Images et sons de la campagne`}>
        <h1>{t`Images et sons`}</h1>
        <UploadZone onStored={medias.add} />
        <KindFilter kind={kind} onChange={setKind} />
        {report && <p role="status">{report}</p>}
        {campaign && checkedMedias.length > 0 && (
          <CheckedMedias medias={checkedMedias} {...transfer} game={campaign.game} onClear={() => setChecked(new Set())} />
        )}
        {medias.entries.length === 0 ? (
          <p>
            {t`Aucun fichier pour l’instant. Ajoutes-en ici, ou choisis-en dans la`}{' '}
            <Link href={`${root}/library`} className="text-link">
              {t`bibliothèque commune`}
            </Link>
            .
          </p>
        ) : (
          <MediaTable
            medias={visible}
            openedId={openedId}
            onOpen={setOpenedId}
            checked={checked}
            onCheck={setChecked}
            shelfOf={(media) => (isCommon(media) ? t`Commune` : t`Campagne`)}
            lastColumn={{ title: t`Utilisé dans`, cell: (media) => usersOf(media).map((user) => user.name).join(', ') }}
          />
        )}
      </section>
      {opened && (
        <MediaSheet key={`${opened.document.id}:${opened.epoch}`} entry={opened} onClose={() => setOpenedId(null)}>
          {campaign && <MediaPlace key={opened.document.id} media={opened.document} {...transfer} game={campaign.game} />}
          {openedUsers.length > 0 ? (
            <p className="quiet">{t`Utilisé dans ${openedUsers.map((user) => user.name).join(', ')}.`}</p>
          ) : (
            <>
              <button className="start" onClick={() => attempt(() => medias.remove(opened.document.id))}>
                {t`Retirer de la campagne`}
              </button>
              <p className="quiet">
                {isCommon(opened.document)
                  ? t`Il restera dans la bibliothèque commune.`
                  : t`Le fichier n’est pas supprimé : s’il ne sert à aucune autre campagne, il passe dans « À ranger ».`}
              </p>
            </>
          )}
          {failed && <p role="alert">{t`Le serveur ne répond pas. Réessaie.`}</p>}
        </MediaSheet>
      )}
    </main>
  );
}
