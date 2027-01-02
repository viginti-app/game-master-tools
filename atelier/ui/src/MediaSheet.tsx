import { useState, type ReactNode } from 'react';
import { fileAddress, thumbnailAddress, type Media, type MediaKind } from './api';
import type { Entry } from './documentStore';
import { SaveProblem } from './feedback';
import { MEDIA_KINDS, soundKinds } from './labels';
import { sizeOf } from './size';
import { medias } from './stores';
import { t } from './i18n';

/** Give it a key made of the id and the epoch: the keywords are edited as one text. */
export function MediaSheet({ entry, onClose, children }: { entry: Entry<Media>; onClose: () => void; children?: ReactNode }) {
  const { document } = entry;
  const [tags, setTags] = useState(document.tags.join(', '));
  const edit = (changes: Partial<Media>) => medias.edit(document.id, changes);

  return (
    <aside className="media-sheet" aria-label={t`Fichier ouvert`}>
      <div className="row spread">
        <h2>{MEDIA_KINDS[document.kind].one}</h2>
        <button onClick={onClose}>{t`Fermer`}</button>
      </div>
      <SaveProblem store={medias} entry={entry} />
      {!document.path && (
        <p className="notice">
          {t`Ce fichier n’est plus dans la bibliothèque. Remets-le n’importe où dans le dossier : il sera reconnu.`}
        </p>
      )}
      {document.path && document.kind === 'image' && (
        <a href={fileAddress(document.id)} target="_blank" rel="noreferrer" title={t`Ouvrir en grand`}>
          <img src={thumbnailAddress(document.id)} alt={document.name} />
        </a>
      )}
      {document.path && document.kind !== 'image' && (
        <audio key={document.id} src={fileAddress(document.id)} controls preload="none" />
      )}
      <label>
        {t`Nom`}
        <input value={document.name} maxLength={200} onChange={(event) => edit({ name: event.target.value })} />
      </label>
      {document.kind !== 'image' && (
        <label>
          {t`Type`}
          <select value={document.kind} onChange={(event) => edit({ kind: event.target.value as MediaKind })}>
            {soundKinds.map((kind) => (
              <option key={kind} value={kind}>
                {MEDIA_KINDS[kind].one}
              </option>
            ))}
          </select>
        </label>
      )}
      <label>
        {t`Mots-clés, séparés par des virgules`}
        <input
          value={tags}
          placeholder={t`forêt, nuit`}
          onChange={(event) => {
            setTags(event.target.value);
            edit({ tags: parseTags(event.target.value) });
          }}
        />
      </label>
      {document.path && (
        <p className="quiet path">
          {document.path} ({sizeOf(document.size)})
        </p>
      )}
      {children}
    </aside>
  );
}

const parseTags = (text: string) => [
  ...new Set(
    text
      .split(',')
      .map((tag) => tag.trim())
      .filter(Boolean),
  ),
];
