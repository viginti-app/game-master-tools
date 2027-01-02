import { locale, t } from './i18n';

/** Of a file, for people. */
export const sizeOf = (bytes: number) =>
  bytes < 1e6
    ? t`${Math.ceil(bytes / 1e3)} ko`
    : t`${(bytes / 1e6).toLocaleString(locale, { maximumFractionDigits: 1 })} Mo`;
