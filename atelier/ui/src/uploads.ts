import { useSyncExternalStore } from 'react';
import { HttpError } from './api';
import { t } from './i18n';

export interface UploadProgress {
  done: number;
  total: number;
  failures: string[];
}

interface Upload {
  file: File;
  store: (file: File) => Promise<void>;
}

const IDLE: UploadProgress = { done: 0, total: 0, failures: [] };

let progress = IDLE;
const queue: Upload[] = [];
const listeners = new Set<() => void>();

function publish(changes: Partial<UploadProgress>) {
  progress = { ...progress, ...changes };
  listeners.forEach((listener) => listener());
}

export const isUploading = () => progress.done < progress.total;

/** Sends the files one after the other, even if the person moves on to another page. */
export function upload(files: File[], store: Upload['store']) {
  const running = isUploading();
  if (!running) publish(IDLE);
  queue.push(...files.map((file) => ({ file, store })));
  publish({ total: progress.total + files.length });
  if (!running) void sendAll();
}

async function sendAll() {
  for (let next = queue.shift(); next; next = queue.shift()) {
    try {
      await next.store(next.file);
    } catch (error) {
      publish({ failures: [...progress.failures, t`${next.file.name} : ${reasonOf(error)}`] });
    }
    publish({ done: progress.done + 1 });
  }
}

export function reasonOf(error: unknown) {
  if (!(error instanceof HttpError)) return t`le serveur ne répond pas.`;
  const { body } = error;
  if (typeof body === 'string' && body) return body;
  const detail = (body as { detail?: unknown } | null)?.detail;
  return typeof detail === 'string' ? detail : t`refusé par le serveur.`;
}

export const forgetFailures = () => publish({ failures: [] });

export const useUploads = () =>
  useSyncExternalStore(
    (listener) => {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    () => progress,
  );
