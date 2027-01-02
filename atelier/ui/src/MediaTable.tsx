import type { ReactNode } from 'react';
import { thumbnailAddress, type Media } from './api';
import { MEDIA_KINDS } from './labels';
import { t } from './i18n';

interface Props {
  medias: Media[];
  openedId: string | null;
  onOpen: (id: string) => void;
  checked: ReadonlySet<string>;
  onCheck: (checked: Set<string>) => void;
  /** Adds a column with the library of each one. */
  shelfOf?: (media: Media) => string;
  lastColumn: { title: string; cell: (media: Media) => ReactNode };
}

export function MediaTable({ medias, openedId, onOpen, checked, onCheck, shelfOf, lastColumn }: Props) {
  const every = medias.length > 0 && medias.every((media) => checked.has(media.id));
  const toggle = (id: string) => {
    const next = new Set(checked);
    if (!next.delete(id)) next.add(id);
    onCheck(next);
  };
  return (
    <table className="medias">
      <thead>
        <tr>
          <th className="check">
            <input
              type="checkbox"
              checked={every}
              aria-label={t`Cocher tous les fichiers affichés`}
              onChange={() => onCheck(every ? new Set() : new Set(medias.map((media) => media.id)))}
            />
          </th>
          <th>{t`Nom`}</th>
          <th>{t`Type`}</th>
          <th>{t`Mots-clés`}</th>
          {shelfOf && <th>{t`Bibliothèque`}</th>}
          <th>{lastColumn.title}</th>
        </tr>
      </thead>
      <tbody>
        {medias.map((media) => (
          <tr key={media.id} className={media.id === openedId ? 'opened' : undefined}>
            <td className="check">
              <input type="checkbox" checked={checked.has(media.id)} aria-label={t`Cocher ${media.name}`} onChange={() => toggle(media.id)} />
            </td>
            <td>
              <button className="media-name" aria-pressed={media.id === openedId} onClick={() => onOpen(media.id)}>
                {media.kind === 'image' && media.path ? (
                  <img src={thumbnailAddress(media.id)} alt="" loading="lazy" />
                ) : (
                  <span className="no-picture" aria-hidden="true">
                    {media.kind === 'image' ? '' : '♪'}
                  </span>
                )}
                <span>
                  {media.name.trim() || t`Sans nom`}
                  {!media.path && <span className="absent">{t`Fichier absent`}</span>}
                </span>
              </button>
            </td>
            <td>{MEDIA_KINDS[media.kind].one}</td>
            <td className="quiet">{media.tags.join(', ')}</td>
            {shelfOf && <td>{shelfOf(media)}</td>}
            <td>{lastColumn.cell(media)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
