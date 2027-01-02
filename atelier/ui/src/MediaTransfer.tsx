import { useState } from 'react';
import { library, type Media, type MediaLibrary } from './api';
import { useStore } from './documentStore';
import { useAttempt } from './feedback';
import { campaigns, medias as store } from './stores';
import type { CampaignMedias } from './useCampaignMedias';
import { useSystems } from './useSystems';
import { plural, t } from './i18n';

interface Props {
  medias: Media[];
  /** The library on the page. Null for files that are in none. */
  from: MediaLibrary | null;
  campaign: CampaignMedias;
  game: string;
  onDone: (report: string) => void;
}

const keyOf = (one: MediaLibrary) => ('game' in one ? `game:${one.game}` : `campaign:${one.campaignId}`);

/** Moves or copies images and sounds to another library. What uses them is not touched. */
export function MediaTransfer({ medias, from, campaign, game, onDone }: Props) {
  const { systems, nameOf } = useSystems();
  const { entries } = useStore(campaigns);
  const common: MediaLibrary = { game };
  const own: MediaLibrary = { campaignId: campaign.campaignId };
  const [chosen, setChosen] = useState(keyOf(from && 'game' in from ? own : common));
  const [failed, attempt] = useAttempt();

  const games = [...new Set([game, ...systems.map((system) => system.id)])].map((id) => ({ to: { game: id } as MediaLibrary, name: nameOf(id) }));
  const others = entries.map(({ document }) => ({ to: { campaignId: document.id } as MediaLibrary, name: document.name }));
  const elsewhere = ({ to }: { to: MediaLibrary }) => !from || keyOf(to) !== keyOf(from);
  const target = [...games, ...others].find(({ to }) => keyOf(to) === chosen)?.to;

  const send = (copy: boolean) =>
    attempt(async () => {
      if (!target) return;
      // What is being typed in a sheet goes first, or the answer would be ignored.
      await store.flush();
      const { medias: sent, kept } = await library.transfer(medias.map((media) => media.id), target, copy || !from ? undefined : from);
      store.absorb(sent);
      await campaign.refresh();
      const total = sent.length;
      const done = copy ? plural(total, t`Fichier copié.`, t`${total} fichiers copiés.`) : plural(total, t`Fichier déplacé.`, t`${total} fichiers déplacés.`);
      const names = sent.filter((media) => kept.includes(media.id)).map((media) => media.name);
      onDone(names.length === 0 ? done : t`${done} Toujours aussi dans la campagne, qui s’en sert : ${names.join(', ')}.`);
    });

  return (
    <div className="media-transfer">
      <label>
        {t`Vers`}
        <select value={chosen} onChange={(event) => setChosen(event.target.value)}>
          <optgroup label={t`Bibliothèques communes`}>
            {games.filter(elsewhere).map(({ to, name }) => (
              <option key={keyOf(to)} value={keyOf(to)}>
                {t`Commune : ${name}`}
              </option>
            ))}
          </optgroup>
          <optgroup label={t`Campagnes`}>
            {others.filter(elsewhere).map(({ to, name }) => (
              <option key={keyOf(to)} value={keyOf(to)}>
                {name}
              </option>
            ))}
          </optgroup>
        </select>
      </label>
      <div className="row">
        <button onClick={() => send(false)}>{t`Déplacer`}</button>
        {from && <button onClick={() => send(true)}>{t`Copier`}</button>}
      </div>
      {failed && <p role="alert">{t`Le serveur ne répond pas. Réessaie.`}</p>}
    </div>
  );
}

/** For one file: says where it is, and takes it elsewhere. */
export function MediaPlace({ media, ...rest }: Omit<Props, 'medias'> & { media: Media }) {
  const { nameOf } = useSystems();
  const places = [
    ...(rest.campaign.has(media.id) ? [t`Cette campagne`] : []),
    ...media.games.map((game) => t`Commune : ${nameOf(game)}`),
  ];
  return (
    <section className="media-place" aria-labelledby="media-place">
      <h3 id="media-place">{t`Bibliothèque`}</h3>
      <p>{places.length > 0 ? places.join(', ') : t`Aucune pour l’instant`}</p>
      <MediaTransfer medias={[media]} {...rest} />
    </section>
  );
}

/** For the files checked in a list. */
export function CheckedMedias({ onClear, ...rest }: Props & { onClear: () => void }) {
  return (
    <div className="checked-medias" role="group" aria-label={t`Fichiers cochés`}>
      <span>{plural(rest.medias.length, t`${rest.medias.length} fichier coché`, t`${rest.medias.length} fichiers cochés`)}</span>
      <MediaTransfer {...rest} />
      <button onClick={onClear}>{t`Tout décocher`}</button>
    </div>
  );
}
