/**
 * Bản dùng cho trình duyệt (chỉ để xem thử giao diện): tệp nằm trong bộ nhớ của tab
 * và mất khi tải lại trang. Trên điện thoại, `files.ts` lưu tệp thật vào bộ nhớ máy.
 */
export type StoredFile = { relPath: string; bytes: number };
export type DownloadHandle = { done: Promise<StoredFile>; cancel: () => void };
export type ImportedFile = StoredFile & { name: string };

export const canSaveFiles = true;
export class DownloadCancelled extends Error {}

const blobs = new Map<string, string>();

export function uriFor(relPath: string): string {
  return blobs.get(relPath) ?? '';
}

export function fileExists(relPath: string): boolean {
  return blobs.has(relPath);
}

export function startDownload(
  key: string,
  url: string,
  onProgress: (fraction: number | null, bytes: number) => void,
): DownloadHandle {
  const controller = new AbortController();
  const done = (async () => {
    let res: Response;
    try {
      res = await fetch(url, { signal: controller.signal });
    } catch (e) {
      if (controller.signal.aborted) throw new DownloadCancelled();
      throw e;
    }
    if (!res.ok || !res.body) throw new Error(`HTTP ${res.status}`);
    const total = Number(res.headers.get('content-length')) || 0;
    const reader = res.body.getReader();
    const chunks: BlobPart[] = [];
    let received = 0;
    for (;;) {
      let step: ReadableStreamReadResult<Uint8Array>;
      try {
        step = await reader.read();
      } catch (e) {
        if (controller.signal.aborted) throw new DownloadCancelled();
        throw e;
      }
      if (step.done) break;
      chunks.push(step.value as BlobPart);
      received += step.value.byteLength;
      onProgress(total > 0 ? received / total : null, received);
    }
    const blob = new Blob(chunks, { type: res.headers.get('content-type') ?? 'audio/mpeg' });
    const relPath = `memory/${key}`;
    blobs.set(relPath, URL.createObjectURL(blob));
    return { relPath, bytes: blob.size };
  })();
  return { done, cancel: () => controller.abort() };
}

export function removeStored(relPath: string): void {
  const url = blobs.get(relPath);
  if (url) URL.revokeObjectURL(url);
  blobs.delete(relPath);
}

export function importAudioFiles(): Promise<ImportedFile[]> {
  return new Promise((resolve) => {
    const input = document.createElement('input');
    input.type = 'file';
    input.accept = 'audio/*';
    input.multiple = true;
    input.onchange = () => {
      const out: ImportedFile[] = [];
      for (const f of Array.from(input.files ?? [])) {
        const relPath = `memory/local:${f.name}:${f.size}`;
        blobs.set(relPath, URL.createObjectURL(f));
        out.push({ relPath, bytes: f.size, name: f.name });
      }
      resolve(out);
    };
    input.oncancel = () => resolve([]);
    input.click();
  });
}

export function freeDiskBytes(): number | null {
  return null;
}
