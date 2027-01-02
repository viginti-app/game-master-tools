import { useEffect, useRef, useState, type DragEvent } from 'react';
import { bookAddress, uploadBook, type Book, type BookKind } from './api';
import { useStore, type Entry } from './documentStore';
import { SaveProblem, SaveStatusLine, UndoRemoval, useAttempt } from './feedback';
import { sizeOf } from './size';
import { books } from './stores';
import { TopBar } from './TopBar';
import { UploadFailures, UploadProgress } from './UploadZone';
import { upload } from './uploads';
import { useSystems } from './useSystems';
import { locale, plural, t } from './i18n';

const KINDS: Record<BookKind, string> = { rules: t`Règles`, companion: t`Companion` };

/** The PDFs of each game system. */
export function BooksPage() {
  const { loading, entries } = useStore(books);
  const { systems, nameOf } = useSystems();
  useEffect(() => void books.refresh(), []);
  // A book can outlive its system, when its removal is undone.
  const games = [...new Set([...systems.map((system) => system.id), ...entries.map((entry) => entry.document.game)])];

  return (
    <>
      <TopBar place="books">
        <SaveStatusLine entries={entries} />
      </TopBar>
      <main className="home">
        <div className="page-head">
          <h1>{t`Livres de règles`}</h1>
          <UploadProgress />
        </div>
        <p>{t`Les règles et les companions en PDF, rangés par système de jeu. Toutes les campagnes d’un même jeu les partagent ; ils ne partent pas dans le fichier d’une campagne.`}</p>
        <UploadFailures />
        {loading === 'waiting' && <p>{t`Chargement…`}</p>}
        {loading === 'failed' && (
          <p role="alert">
            {t`Le serveur ne répond pas.`}{' '}<button onClick={() => void books.refresh()}>{t`Réessayer`}</button>
          </p>
        )}
        {loading === 'ready' &&
          games.map((game) => (
            <GameBooks key={game} game={game} name={nameOf(game)} entries={entries.filter((entry) => entry.document.game === game)} />
          ))}
        {entries.length > 0 && (
          <p className="quiet">{t`Retirer un livre le fait disparaître d’ici ; son fichier reste dans la bibliothèque.`}</p>
        )}
        <div className="toasts">
          <UndoRemoval store={books} />
        </div>
      </main>
    </>
  );
}

const inShelfOrder = (a: Entry<Book>, b: Entry<Book>) =>
  // By date of arrival, which their ids follow: sorting by name would move a row while its name is typed.
  Number(b.document.kind === 'rules') - Number(a.document.kind === 'rules') || a.document.id.localeCompare(b.document.id);

function GameBooks({ game, name, entries }: { game: string; name: string; entries: Entry<Book>[] }) {
  const picker = useRef<HTMLInputElement>(null);
  const [over, setOver] = useState(false);

  const send = (list: FileList | null) => {
    const files = [...(list ?? [])];
    if (files.length) upload(files, async (file) => books.absorb([await uploadBook(file, game)]));
  };
  const drop = (event: DragEvent) => {
    event.preventDefault();
    setOver(false);
    send(event.dataTransfer.files);
  };

  return (
    <section
      className={over ? 'game-books over' : 'game-books'}
      aria-label={t`Livres de ${name}`}
      onDragOver={(event) => {
        event.preventDefault();
        setOver(true);
      }}
      onDragLeave={(event) => {
        if (!event.currentTarget.contains(event.relatedTarget as Node | null)) setOver(false);
      }}
      onDrop={drop}
    >
      <div className="row spread">
        <h2>{name}</h2>
        <button aria-label={t`Ajouter des PDF pour ${name}`} onClick={() => picker.current?.click()}>
          {t`Ajouter des PDF`}
        </button>
        <input
          ref={picker}
          type="file"
          multiple
          hidden
          accept=".pdf"
          onChange={(event) => {
            send(event.target.files);
            event.target.value = '';
          }}
        />
      </div>
      {entries.length === 0 ? (
        <p className="quiet">{t`Aucun livre. Dépose les PDF ici.`}</p>
      ) : (
        <table>
          <thead>
            <tr>
              <th>{t`Livre`}</th>
              <th>{t`Type`}</th>
              <th>{t`Contenu`}</th>
              <th>{t`Joueurs`}</th>
              <th />
            </tr>
          </thead>
          <tbody>
            {[...entries].sort(inShelfOrder).map((entry) => (
              <BookRow key={entry.document.id} entry={entry} />
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}

function BookRow({ entry }: { entry: Entry<Book> }) {
  const { document: book } = entry;
  const [failed, attempt] = useAttempt();
  const edit = (changes: Partial<Book>) => books.edit(book.id, changes);

  return (
    <>
      <tr>
        <td>
          <input value={book.name} maxLength={200} aria-label={t`Nom du livre`} onChange={(event) => edit({ name: event.target.value })} />
        </td>
        <td>
          <select value={book.kind} aria-label={t`Type`} onChange={(event) => edit({ kind: event.target.value as BookKind })}>
            {Object.entries(KINDS).map(([kind, label]) => (
              <option key={kind} value={kind}>
                {label}
              </option>
            ))}
          </select>
        </td>
        <td className="quiet">
          {book.pages === null
            ? t`pages illisibles`
            : `${plural(book.pages, t`${book.pages.toLocaleString(locale)} page`, t`${book.pages.toLocaleString(locale)} pages`)}, ${book.searchable ? t`texte` : t`scan, sans recherche`}`}
          <br />
          {sizeOf(book.size)}
          {book.missing && <span className="absent">{t`Fichier absent`}</span>}
        </td>
        <td>
          <label className="check">
            <input
              type="checkbox"
              checked={book.visibleToPlayers}
              aria-label={t`${book.name} visible des joueurs`}
              onChange={(event) => edit({ visibleToPlayers: event.target.checked })}
            />
            {t`Visible`}
          </label>
        </td>
        <td>
          <div className="row">
            {!book.missing && (
              <a className="button" href={bookAddress(book.id)} target="_blank" rel="noreferrer" aria-label={t`Ouvrir ${book.name}`}>
                {t`Ouvrir`}
              </a>
            )}
            <button aria-label={t`Retirer ${book.name}`} onClick={() => attempt(() => books.remove(book.id))}>
              {t`Retirer`}
            </button>
          </div>
        </td>
      </tr>
      {(failed || ['conflict', 'deleted', 'refused'].includes(entry.status)) && (
        <tr>
          <td colSpan={5}>
            <SaveProblem store={books} entry={entry} />
            {failed && <p role="alert">{t`Le serveur ne répond pas. Réessaie.`}</p>}
          </td>
        </tr>
      )}
    </>
  );
}
