/**
 * Runs `task` for every item with at most `limit` running at once, and returns the results in the order of the items. After
 * one fails nothing new is started; the ones already running are waited for (so nothing is still writing to a directory
 * the caller is about to remove), and then the first error is thrown.
 */
export async function mapWithConcurrency<T, R>(items: readonly T[], limit: number,
  task: (item: T, index: number) => Promise<R>): Promise<R[]> {
  const results = new Array<R>(items.length);
  const errors: unknown[] = [];
  let next = 0;
  const worker = async () => {
    while (errors.length === 0) {
      const index = next++;
      if (index >= items.length) return;
      try { results[index] = await task(items[index]!, index); }
      catch (error) { errors.push(error); return; }
    }
  };
  await Promise.all(Array.from({ length: Math.max(1, Math.min(Math.floor(limit), items.length)) }, worker));
  if (errors.length > 0) throw errors[0];
  return results;
}
