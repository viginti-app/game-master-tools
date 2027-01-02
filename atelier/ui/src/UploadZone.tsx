import { useRef, useState, type DragEvent } from 'react';
import { library, type Media, type MediaKind } from './api';
import { MEDIA_KINDS, soundKinds } from './labels';
import { forgetFailures, upload, useUploads } from './uploads';
import { t } from './i18n';

const IMAGES = '.jpg,.jpeg,.png,.webp,.gif,.avif';
const ACCEPTED = `${IMAGES},.wav,.mp3,.flac,.ogg,.opus,.m4a,.aac`;

interface Props {
  onStored: (media: Media) => Promise<void> | void;
  imagesOnly?: boolean;
  /** The game whose common library takes them, or none when they are for a campaign. */
  game?: string;
}

export function UploadZone({ onStored, imagesOnly = false, game }: Props) {
  const picker = useRef<HTMLInputElement>(null);
  const [soundKind, setSoundKind] = useState<MediaKind>('musique');
  const [over, setOver] = useState(false);

  const send = (list: FileList | null) => {
    const files = [...(list ?? [])].filter((file) => !imagesOnly || IMAGES.split(',').some((end) => file.name.toLowerCase().endsWith(end)));
    if (files.length) upload(files, async (file) => onStored(await library.upload(file, soundKind, game)));
  };
  const drop = (event: DragEvent) => {
    event.preventDefault();
    setOver(false);
    send(event.dataTransfer.files);
  };

  return (
    <div>
      <div
        className={over ? 'drop-zone over' : 'drop-zone'}
        onDragOver={(event) => {
          event.preventDefault();
          setOver(true);
        }}
        onDragLeave={() => setOver(false)}
        onDrop={drop}
      >
        <button onClick={() => picker.current?.click()}>{t`Ajouter des fichiers`}</button>
        <span className="quiet">{t`ou dépose-les ici`}</span>
        <input
          ref={picker}
          type="file"
          multiple
          hidden
          accept={imagesOnly ? IMAGES : ACCEPTED}
          onChange={(event) => {
            send(event.target.files);
            event.target.value = '';
          }}
        />
        {!imagesOnly && (
          <label className="inline">
            {t`Ranger les sons comme`}
            <select value={soundKind} onChange={(event) => setSoundKind(event.target.value as MediaKind)}>
              {soundKinds.map((kind) => (
                <option key={kind} value={kind}>
                  {MEDIA_KINDS[kind].one}
                </option>
              ))}
            </select>
          </label>
        )}
        <UploadProgress />
      </div>
      <UploadFailures />
    </div>
  );
}

export function UploadProgress() {
  const { done, total } = useUploads();
  return done < total && <span role="status">{t`Envoi du fichier ${done + 1} sur ${total}…`}</span>;
}

export function UploadFailures() {
  const { failures } = useUploads();
  if (failures.length === 0) return null;
  return (
    <div className="notice" role="alert">
      <ul>
        {failures.map((failure, index) => (
          <li key={index}>{failure}</li>
        ))}
      </ul>
      <button onClick={forgetFailures}>{t`Compris`}</button>
    </div>
  );
}
