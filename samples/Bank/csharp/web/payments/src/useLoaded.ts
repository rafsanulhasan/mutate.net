import { useCallback, useEffect, useState } from 'react';

export interface Loaded<T> {
  value: T | undefined;
  error: string | undefined;
  reload: () => void;
}

/** Loads a value whenever the key changes, and forgets answers that arrive after that. No key, no request. */
export function useLoaded<T>(key: string | undefined, load: (key: string) => Promise<T>): Loaded<T> {
  const [state, setState] = useState<{ key?: string; value?: T; error?: string }>({});
  const [round, setRound] = useState(0);

  useEffect(() => {
    if (key === undefined) {
      return;
    }

    let current = true;
    load(key).then(
      (value) => current && setState({ key, value }),
      (error: Error) => current && setState({ key, error: error.message }),
    );
    return () => {
      current = false;
    };
  }, [key, load, round]);

  const reload = useCallback(() => setRound((r) => r + 1), []);
  const fresh = state.key === key;
  return { value: fresh ? state.value : undefined, error: fresh ? state.error : undefined, reload };
}
