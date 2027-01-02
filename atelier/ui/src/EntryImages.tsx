import { useEffect, useRef, useState } from 'react';
import { fileAddress, library, thumbnailAddress, type LoreEntry, type Media } from './api';
import type { DocumentStore } from './documentStore';
import { useAttempt } from './feedback';
import { UploadZone } from './UploadZone';
import type { CampaignMedias } from './useCampaignMedias';
import { t } from './i18n';

const TYPING_DELAY = 250;

interface Props {
  entry: LoreEntry;
  store: DocumentStore<LoreEntry>;
  medias: CampaignMedias;
}

/** The pictures of an entry, taken from the libraries or sent there. */
export function EntryImages({ entry, store, medias }: Props) {
  const [choosing, setChoosing] = useState(false);
  const [failed, attempt] = useAttempt();
  const images = entry.imageIds.flatMap((id) => medias.entries.find(({ document }) => document.id === id)?.document ?? []);

  // Several files may arrive one after the other, even once this page is closed: always start from the latest list.
  const change = (next: (ids: string[]) => string[]) => {
    const latest = store.getSnapshot().entries.find(({ document }) => document.id === entry.id);
    if (!latest) return;
    const imageIds = next(latest.document.imageIds);
    const { pawnId } = latest.document;
    store.edit(entry.id, { imageIds, pawnId: pawnId && imageIds.includes(pawnId) ? pawnId : null });
  };
  const add = async (media: Media) => {
    await medias.add(media);
    change((ids) => [...ids.filter((id) => id !== media.id), media.id]);
  };
  const remove = (id: string) => change((ids) => ids.filter((other) => other !== id));

  return (
    <section className="entry-images" aria-labelledby="entry-images">
      <div className="row spread">
        <h2 id="entry-images">{t`Images`}</h2>
        <button aria-expanded={choosing} onClick={() => setChoosing(!choosing)}>
          {choosing ? t`Fermer` : t`Ajouter des images`}
        </button>
      </div>
      {images.length > 0 && (
        <ul>
          {images.map((image) => (
            <li key={image.id}>
              {image.path ? (
                <a href={fileAddress(image.id)} target="_blank" rel="noreferrer" aria-label={t`Voir ${image.name} en grand`}>
                  <img src={thumbnailAddress(image.id)} alt={image.name} loading="lazy" />
                </a>
              ) : (
                <span className="quiet">{t`${image.name} (fichier absent)`}</span>
              )}
              {entry.type === 'pnj' && (
                <label className="inline">
                  <input
                    type="checkbox"
                    checked={image.id === entry.pawnId}
                    aria-label={t`${image.name} sert de pion sur les cartes`}
                    onChange={(event) => store.edit(entry.id, { pawnId: event.target.checked ? image.id : null })}
                  />
                  {t`Pion sur les cartes`}
                </label>
              )}
              <div className="row">
                {image.path && (
                  <a className="text-link" href={fileAddress(image.id)} download={image.path.split('/').pop()} aria-label={t`Télécharger ${image.name}`}>
                    {t`Télécharger`}
                  </a>
                )}
                <button onClick={() => remove(image.id)} aria-label={t`Retirer ${image.name}`}>
                  {t`Retirer`}
                </button>
              </div>
            </li>
          ))}
        </ul>
      )}
      {images.length === 0 && !choosing && <p className="quiet">{t`Aucune image pour l’instant.`}</p>}
      {choosing && (
        <div className="image-choice">
          <UploadZone imagesOnly onStored={add} />
          <LibraryImages
            campaignId={medias.campaignId}
            chosen={entry.imageIds}
            onToggle={(media, on) => void attempt(async () => (on ? remove(media.id) : await add(media)))}
          />
        </div>
      )}
      {failed && <p role="alert">{t`Le serveur ne répond pas. Réessaie.`}</p>}
    </section>
  );
}

interface ChoiceProps {
  medias: CampaignMedias;
  chosenId: string | null;
  /** Null takes the picture away. */
  onChoose: (id: string | null) => void;
}

/** One picture, taken from the libraries or sent there. Once chosen, it belongs to the campaign. */
export function ImageChoice({ medias, chosenId, onChoose }: ChoiceProps) {
  const [failed, attempt] = useAttempt();
  const choose = async (media: Media) => {
    await medias.add(media);
    onChoose(media.id);
  };
  return (
    <div className="image-choice">
      <UploadZone imagesOnly onStored={choose} />
      <LibraryImages
        campaignId={medias.campaignId}
        chosen={chosenId ? [chosenId] : []}
        onToggle={(media, on) => void attempt(async () => (on ? onChoose(null) : await choose(media)))}
      />
      {failed && <p role="alert">{t`Le serveur ne répond pas. Réessaie.`}</p>}
    </div>
  );
}

interface LibraryProps {
  campaignId: string;
  chosen: string[];
  onToggle: (media: Media, on: boolean) => void;
}

function LibraryImages({ campaignId, chosen, onToggle }: LibraryProps) {
  const [query, setQuery] = useState('');
  const [found, setFound] = useState<{ total: number; items: Media[] } | null>(null);
  const [failed, attempt] = useAttempt();
  const latest = useRef(0);

  const search = (kept: Media[]) =>
    attempt(async () => {
      const turn = ++latest.current;
      const page = await library.search(campaignId, query, 'image', kept.length);
      // A slow answer must not replace the one of a later search.
      if (turn === latest.current) setFound({ total: page.total, items: [...kept, ...page.items] });
    });

  useEffect(() => {
    const timer = setTimeout(() => void search([]), TYPING_DELAY);
    return () => clearTimeout(timer);
  }, [query]);

  const items = found?.items.filter((media) => media.path) ?? [];
  return (
    <>
      <input
        type="search"
        value={query}
        onChange={(event) => setQuery(event.target.value)}
        aria-label={t`Chercher une image dans la bibliothèque`}
        placeholder={t`Chercher un nom, un mot-clé ou un dossier`}
      />
      {failed && <p role="alert">{t`Le serveur ne répond pas. Réessaie.`}</p>}
      {found && items.length === 0 && <p className="quiet">{t`Rien trouvé`}</p>}
      <div className="cover-images">
        {items.map((media) => {
          const on = chosen.includes(media.id);
          return (
            <button key={media.id} aria-pressed={on} aria-label={media.name} title={media.name} onClick={() => onToggle(media, on)}>
              <img src={thumbnailAddress(media.id)} alt="" loading="lazy" />
            </button>
          );
        })}
      </div>
      {found && found.items.length < found.total && (
        <button className="start" onClick={() => void search(found.items)}>
          {t`Afficher la suite`}
        </button>
      )}
    </>
  );
}
