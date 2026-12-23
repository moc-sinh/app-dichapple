import { useCallback, useEffect, useState } from 'react';

type AsyncState<T> = { data: T | null; error: string | null; loading: boolean };

/** Gọi một hàm bất đồng bộ mỗi khi `key` đổi, huỷ lần gọi cũ, và cho phép thử lại. */
export function useAsync<T>(key: string | null, run: (signal: AbortSignal) => Promise<T>) {
  const [state, setState] = useState<AsyncState<T>>({ data: null, error: null, loading: key != null });
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    if (key == null) {
      setState({ data: null, error: null, loading: false });
      return;
    }
    const controller = new AbortController();
    setState((s) => ({ data: s.data, error: null, loading: true }));
    run(controller.signal)
      .then((data) => {
        if (!controller.signal.aborted) setState({ data, error: null, loading: false });
      })
      .catch((e: unknown) => {
        if (controller.signal.aborted) return;
        const message = e instanceof Error && e.name === 'SourceError' ? e.message : 'Có lỗi khi tải dữ liệu. Thử lại sau.';
        setState({ data: null, error: message, loading: false });
      });
    return () => controller.abort();
    // `run` được tạo lại mỗi lần vẽ; `key` mới là thứ quyết định khi nào cần gọi lại.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, attempt]);

  const reload = useCallback(() => setAttempt((n) => n + 1), []);
  return { ...state, reload };
}
