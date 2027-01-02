import { useCallback, useEffect, useRef, useState } from 'react';
import { library, type LibraryStatus, type Media, type MediaKind, type MediaShelf } from './api';
import { useStore } from './documentStore';
import { useAttempt } from './feedback';
import { KindFilter } from './KindFilter';
import { MediaSheet } from './MediaSheet';
import { MediaTable } from './MediaTable';
import { CheckedMedias, MediaPlace } from './MediaTransfer';
import { medias } from './stores';
import { UploadZone } from './UploadZone';
import type { CampaignMedias } from './useCampaignMedias';
import { useSystems } from './useSystems';
import { locale, plural, t } from './i18n';

const TYPING_DELAY = 250;
const STATUS_DELAY = 1500;

/** The common library of a game, and the files that no library holds yet. */
export function LibraryView({ campaign, game }: { campaign: CampaignMedias; game: string }) {
  const { nameOf } = useSystems();
  const [shelf, setShelf] = useState<MediaShelf>('common');
  const { entries } = useStore(medias);
  const [query, setQuery] = useState('');
  const [kind, setKind] = useState<MediaKind | null>(null);
  const [found, setFound] = useState<{ total: number; ids: string[] } | null>(null);
  const [checked, setChecked] = useState<ReadonlySet<string>>(new Set());
  const [report, setReport] = useState('');
  const [openedId, setOpenedId] = useState<string | null>(null);
  const [searchFailed, attemptSearch] = useAttempt();
  const [failed, attempt] = useAttempt();
  const latest = useRef(0);

  const search = useCallback(
    (kept: string[] = []) =>
      attemptSearch(async () => {
        const turn = ++latest.current;
        const page = await library.search(campaign.campaignId, query, kind, kept.length, shelf);
        // A slow answer must not replace the one of a later search.
        if (turn !== latest.current) return;
        medias.absorb(page.items);
        setFound({ total: page.total, ids: [...new Set([...kept, ...page.items.map((media) => media.id)])] });
      }),
    // attemptSearch only sets a state.
    [campaign.campaignId, query, kind, shelf],
  );

  useEffect(() => {
    const timer = setTimeout(search, TYPING_DELAY);
    return () => clearTimeout(timer);
  }, [search]);

  const [status, readFolder] = useLibraryStatus(() => {
    search();
    void campaign.refresh();
  });
  const byId = new Map(entries.map((entry) => [entry.document.id, entry]));
  const listed = (found?.ids ?? []).flatMap((id) => byId.get(id)?.document ?? []);
  // What was just moved leaves the list at once.
  const shown = listed.filter((media) => (shelf === 'common' ? media.games.includes(game) : media.games.length === 0 && !campaign.has(media.id)));
  const total = (found?.total ?? 0) - (listed.length - shown.length);
  const checkedMedias = shown.filter((media) => checked.has(media.id));
  const transfer = {
    from: shelf === 'common' ? { game } : null,
    campaign,
    game,
    onDone: (done: string) => {
      setReport(done);
      setChecked(new Set());
      search();
    },
  };
  const change = (next: MediaShelf) => {
    if (next === shelf) return;
    setShelf(next);
    setFound(null);
    setOpenedId(null);
    setChecked(new Set());
    setReport('');
  };
  const opened = openedId ? byId.get(openedId) : undefined;

  return (
    <main className="columns">
      <section className="wide" aria-label={t`Bibliothèque commune`}>
        <div className="row spread">
          <h1>{t`Bibliothèque commune de ${nameOf(game)}`}</h1>
          <div className="row">
            <LibraryStatusLine status={status} />
            <button onClick={() => attempt(readFolder)} disabled={status?.state === 'reading'}>
              {t`Relire le dossier`}
            </button>
          </div>
        </div>
        {failed && <p role="alert">{t`Le serveur ne répond pas. Réessaie.`}</p>}
        <div className="toolbar" role="group" aria-label={t`Rangement`}>
          <button aria-pressed={shelf === 'common'} onClick={() => change('common')}>
            {t`En commun`}
          </button>
          <button aria-pressed={shelf === 'unsorted'} onClick={() => change('unsorted')}>
            {t`À ranger`}
          </button>
        </div>
        <p className="quiet">
          {shelf === 'common'
            ? t`Ce que toutes les campagnes de ce jeu peuvent reprendre. Le reste va dans « Images et sons » de chaque campagne.`
            : t`Les fichiers du dossier qui ne sont ni en commun, ni dans une campagne, quel que soit le jeu.`}
        </p>
        {shelf === 'common' && <UploadZone game={game} onStored={() => search()} />}
        <input
          type="search"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
          aria-label={t`Chercher dans la bibliothèque`}
          placeholder={t`Chercher un nom, un mot-clé ou un dossier`}
        />
        <KindFilter kind={kind} onChange={setKind} />
        {searchFailed && (
          <p role="alert">
            {t`Le serveur ne répond pas.`}{' '}<button onClick={() => search()}>{t`Réessayer`}</button>
          </p>
        )}
        {found && (
          <p role="status" className="quiet">
            {total === 0 ? t`Rien trouvé` : plural(total, t`${total.toLocaleString(locale)} fichier`, t`${total.toLocaleString(locale)} fichiers`)}
          </p>
        )}
        {report && <p role="status">{report}</p>}
        {checkedMedias.length > 0 && <CheckedMedias key={shelf} medias={checkedMedias} {...transfer} onClear={() => setChecked(new Set())} />}
        {shelf === 'unsorted' && total > shown.length && (
          <button
            className="start"
            onClick={() =>
              attempt(async () => {
                await library.shareUnsorted(game, query, kind);
                search();
              })
            }
          >
            {t`Mettre ces ${total.toLocaleString(locale)} fichiers en commun`}
          </button>
        )}
        {shown.length > 0 && (
          <MediaTable
            medias={shown}
            openedId={openedId}
            onOpen={setOpenedId}
            checked={checked}
            onCheck={setChecked}
            lastColumn={{
              title: t`Campagne`,
              cell: (media: Media) =>
                campaign.has(media.id) ? (
                  <span className="quiet">{t`Déjà dans la campagne`}</span>
                ) : (
                  <button onClick={() => attempt(() => campaign.add(media))} aria-label={t`Ajouter ${media.name} à la campagne`}>
                    {t`Ajouter`}
                  </button>
                ),
            }}
          />
        )}
        {shown.length < total && (
          <button className="start" onClick={() => search(shown.map((media) => media.id))}>
            {t`Afficher la suite`}
          </button>
        )}
      </section>
      {opened && (
        <MediaSheet key={`${opened.document.id}:${opened.epoch}`} entry={opened} onClose={() => setOpenedId(null)}>
          <MediaPlace key={opened.document.id} media={opened.document} {...transfer} />
        </MediaSheet>
      )}
    </main>
  );
}

/** Follows the reading of the folder, and calls back when it is over. */
function useLibraryStatus(onRead: () => void): [LibraryStatus | null, () => Promise<void>] {
  const [status, setStatus] = useState<LibraryStatus | null>(null);
  const [asked, setAsked] = useState(0);
  const read = useRef(onRead);
  useEffect(() => {
    read.current = onRead;
  });

  useEffect(() => {
    let timer: ReturnType<typeof setTimeout>;
    let stopped = false;
    let wasReading = asked > 0;
    const look = async () => {
      const current = await library.status().catch(() => null);
      if (stopped) return;
      setStatus(current);
      const reading = current?.state === 'reading';
      if (wasReading && !reading) read.current();
      wasReading = reading;
      if (reading || !current) timer = setTimeout(look, STATUS_DELAY);
    };
    timer = setTimeout(look, asked ? 300 : 0);
    return () => {
      stopped = true;
      clearTimeout(timer);
    };
  }, [asked]);

  return [
    status,
    async () => {
      await library.readFolder();
      setAsked((count) => count + 1);
    },
  ];
}

function LibraryStatusLine({ status }: { status: LibraryStatus | null }) {
  if (!status) return null;
  if (status.state === 'reading') {
    return (
      <span role="status" className="quiet">
        {status.total ? t`Lecture du dossier : ${status.done} sur ${status.total}` : t`Lecture du dossier…`}
      </span>
    );
  }
  if (status.state === 'missing') return <span role="alert">{t`Dossier vide ou introuvable. Le NAS est-il allumé ?`}</span>;
  if (status.state === 'failed') return <span role="alert">{t`La lecture du dossier a échoué.`}</span>;
  if (status.unreadable) return <span role="alert">{t`${status.unreadable} éléments illisibles, ignorés`}</span>;
  return null;
}
