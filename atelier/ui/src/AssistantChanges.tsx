import { useState } from 'react';
import { Link } from 'wouter';
import { HttpError } from './api';
import { assistant, fieldsOf, seriesOf, type Change } from './assistant';
import { refreshAll } from './stores';
import { sceneAddress } from './scenario';
import type { CampaignContent } from './useCampaignContent';
import { OTHER_GAME, useSystems } from './useSystems';
import type { useReading } from './useTeams';
import { locale, t } from './i18n';

const moment = new Intl.DateTimeFormat(locale, { dateStyle: 'long', timeStyle: 'short' });

interface Props {
  campaignId: string;
  root: string;
  content: CampaignContent;
  reading: ReturnType<typeof useReading<Change[]>>;
}

/** What an assistant wrote in the campaign, and the way back. */
export function AssistantChanges({ campaignId, root, content, reading: { value: changes, loading, reload } }: Props) {
  const [busy, setBusy] = useState(false);
  const [problems, setProblems] = useState<Record<string, string>>({});
  const { lore, sessions, scenes, ambiances, maps, medias } = content;
  const named = [
    ...[lore, scenes, ambiances, maps].flatMap((kind) => kind.documents as { id: string; name: string }[]),
    ...medias.entries.map((entry) => entry.document),
  ];
  const { systems, nameOf: gameNameOf } = useSystems();
  const nameOf = (id: string) =>
    named.find((one) => one.id === id)?.name ?? (id === OTHER_GAME || systems.some((system) => system.id === id) ? gameNameOf(id) : '?');

  /** One after the other, the latest first: an older text only comes back once the newer one is gone. */
  const undo = async (list: Change[]) => {
    setBusy(true);
    const found: Record<string, string> = {};
    for (const { id } of list) {
      try {
        await assistant.undo(campaignId, id);
      } catch (error) {
        const status = error instanceof HttpError ? error.status : 0;
        found[id] =
          status === 409
            ? t`Cela a encore changé depuis : rien n’a été touché. L’ancienne version est ci-dessous, à reprendre au besoin.`
            : status === 404
              ? t`Cette page a été supprimée depuis.`
              : t`Le serveur ne répond pas. Réessaie.`;
      }
    }
    setProblems(found);
    refreshAll();
    void medias.refresh();
    reload();
    setBusy(false);
  };

  const addressOf = ({ kind, documentId }: Change) => {
    if (kind === 'campaign') return `${root}/overview`;
    if (kind === 'lore') return lore.documents.some((one) => one.id === documentId) && `${root}/lore?entry=${documentId}`;
    if (kind === 'session') return sessions.documents.some((one) => one.id === documentId) && `${root}/session?session=${documentId}`;
    if (kind === 'ambiance') return ambiances.documents.some((one) => one.id === documentId) && `${root}/ambiances?ambiance=${documentId}`;
    if (kind === 'map') return maps.documents.some((one) => one.id === documentId) && `${root}/maps?map=${documentId}`;
    if (kind === 'item') return `${root}/maps`;
    if (kind.startsWith('media')) return `${root}/media`;
    const scene = scenes.documents.find((one) => one.id === documentId);
    return scene && sceneAddress(root, scene);
  };

  return (
    <main className="sheet">
      <h1>{t`Changements de l’IA`}</h1>
      {loading === 'waiting' && <p>{t`Chargement…`}</p>}
      {loading === 'failed' && !changes && <p role="alert">{t`Le serveur ne répond pas.`}</p>}
      {changes?.length === 0 && <p>{t`Aucun changement pour l’instant.`}</p>}
      {seriesOf(changes ?? []).map((series) => {
        const left = series.filter((change) => !change.undoneAt);
        return (
          <section key={series.at(-1)!.id} className="exchange">
            <div className="series-head">
              <h2>{t`${series[0].by}, le ${moment.format(new Date(series.at(-1)!.at))}`}</h2>
              {left.length > 1 && (
                <button disabled={busy} onClick={() => void undo(left)}>
                  {t`Annuler ces ${left.length} changements`}
                </button>
              )}
            </div>
            {series.map((change) => {
              const address = !(change.created && change.undoneAt) && addressOf(change);
              return (
                <details key={change.id} className="change" open={change.id in problems || undefined}>
                  <summary>
                    <strong>{change.name}</strong>{' '}
                    <span className="quiet">
                      {change.undoneAt ? t`annulé` : change.kind === 'media-left' ? t`parti dans une autre bibliothèque` : change.created ? (change.kind === 'media' ? t`ajouté à la campagne` : t`nouveau`) : fieldsOf(change, nameOf).map((one) => one.label).join(', ')}
                    </span>
                  </summary>
                  {problems[change.id] && <p role="alert">{problems[change.id]}</p>}
                  {fieldsOf(change, nameOf).map(({ field, label, before, after }) => (
                    <div key={field} className="change-field">
                      <h3>{label}</h3>
                      <div className={change.created ? undefined : 'sides'}>
                        {!change.created && (
                          <div>
                            <span className="quiet">{t`Avant`}</span>
                            <p>{before || t`(vide)`}</p>
                          </div>
                        )}
                        <div>
                          {!change.created && <span className="quiet">{t`Après`}</span>}
                          <p>{after || t`(vide)`}</p>
                        </div>
                      </div>
                    </div>
                  ))}
                  <div className="row">
                    {!change.undoneAt && (
                      <button disabled={busy} aria-label={t`Annuler le changement de ${change.name}`} onClick={() => void undo([change])}>
                        {change.created ? t`Retirer` : t`Revenir en arrière`}
                      </button>
                    )}
                    {address && <Link href={address}>{t`Ouvrir`}</Link>}
                  </div>
                </details>
              );
            })}
          </section>
        );
      })}
    </main>
  );
}
