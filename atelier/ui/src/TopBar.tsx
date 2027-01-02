import type { ReactNode } from 'react';
import { Link } from 'wouter';
import { Brand } from './Brand';
import { t } from './i18n';

type Place = 'campaigns' | 'teams' | 'books' | 'settings';

const places: [Place, string, string][] = [
  ['campaigns', '/', t`Campagnes`],
  ['teams', '/teams', t`Équipes`],
  ['books', '/books', t`Livres`],
  ['settings', '/settings', t`Configuration`],
];

/** The same bar on every page, with what the page adds at its end. */
export function TopBar({ place, children }: { place: Place; children?: ReactNode }) {
  return (
    <header className="top">
      <Link href="/" aria-label={t`Viginti, accueil de l’atelier`}>
        <Brand />
      </Link>
      <nav className="places" aria-label={t`Pages de l’atelier`}>
        {places.map(([id, href, label]) => (
          <Link key={id} href={href} aria-current={id === place ? 'page' : undefined}>
            {label}
          </Link>
        ))}
      </nav>
      <div className="top-end">{children}</div>
    </header>
  );
}
