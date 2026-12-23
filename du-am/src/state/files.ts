import { Directory, File, Paths } from 'expo-file-system';

import { hashSeed, safeFileName } from '@/utils/format';

export type StoredFile = {
  /** Đường dẫn tính từ thư mục tài liệu của ứng dụng. Không lưu đường dẫn tuyệt đối vì iOS đổi nó sau mỗi lần cập nhật. */
  relPath: string;
  bytes: number;
};
export type DownloadHandle = { done: Promise<StoredFile>; cancel: () => void };
export type ImportedFile = StoredFile & { name: string };

export const canSaveFiles = true;
export class DownloadCancelled extends Error {}

const ROOT = 'music';
const AUDIO_EXT = /\.(mp3|m4a|aac|wav|flac|ogg|oga|opus|aiff?|wma)$/i;

function folderName(key: string): string {
  return `${safeFileName(key)}-${hashSeed(key).toString(36)}`;
}

export function uriFor(relPath: string): string {
  return new File(Paths.document, relPath).uri;
}

export function fileExists(relPath: string): boolean {
  try {
    return new File(Paths.document, relPath).exists;
  } catch {
    return false;
  }
}

export function startDownload(
  key: string,
  url: string,
  onProgress: (fraction: number | null, bytes: number) => void,
): DownloadHandle {
  const folder = folderName(key);
  const dir = new Directory(Paths.document, ROOT, folder);
  if (dir.exists) dir.delete();
  dir.create({ intermediates: true });

  const task = File.createDownloadTask(url, dir, {
    onProgress: ({ bytesWritten, totalBytes }) => onProgress(totalBytes > 0 ? bytesWritten / totalBytes : null, bytesWritten),
  });

  const done = task
    .downloadAsync()
    .then((file) => {
      if (!file) throw new DownloadCancelled();
      let name = file.name;
      // iOS chọn bộ giải mã theo đuôi tệp, nên tệp không có đuôi âm thanh sẽ không phát được.
      if (!AUDIO_EXT.test(name)) {
        name = `${name || 'bai-hat'}.mp3`;
        file.rename(name);
      }
      const saved = new File(dir, name);
      return { relPath: `${ROOT}/${folder}/${name}`, bytes: saved.size };
    })
    .catch((e) => {
      if (dir.exists) dir.delete();
      throw e;
    });

  return {
    done,
    cancel: () => task.cancel(),
  };
}

export function removeStored(relPath: string): void {
  const dir = new File(Paths.document, relPath).parentDirectory;
  if (dir.exists) dir.delete();
}

/** Mở trình chọn tệp của máy (kể cả Drive, iCloud) và chép các tệp nhạc đã chọn vào ứng dụng. */
export async function importAudioFiles(): Promise<ImportedFile[]> {
  const picked = await File.pickFileAsync({ mimeTypes: ['audio/*'], multipleFiles: true });
  if (picked.canceled) return [];
  const out: ImportedFile[] = [];
  for (const source of picked.result) {
    const name = AUDIO_EXT.test(source.name) ? source.name : `${source.name}.mp3`;
    const folder = folderName(`local:${name}:${source.size}`);
    const dir = new Directory(Paths.document, ROOT, folder);
    if (!dir.exists) dir.create({ intermediates: true });
    const target = new File(dir, name);
    if (!target.exists) await source.copy(target);
    out.push({ relPath: `${ROOT}/${folder}/${name}`, bytes: target.size, name });
  }
  return out;
}

export function freeDiskBytes(): number | null {
  try {
    return Paths.availableDiskSpace;
  } catch {
    return null;
  }
}
