import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { bookmarkService } from "./service";

export const bookmarkKeys = {
  all: ["bookmarks"] as const,
  page: (page: number) => ["bookmarks", page] as const,
  status: (id: string) => ["bookmarks", "status", id] as const,
};
export function useBookmarkStatus(id: string) {
  return useQuery({
    queryKey: bookmarkKeys.status(id),
    queryFn: () => bookmarkService.status(id),
    enabled: Boolean(id),
  });
}
export function useBookmarks(page: number) {
  return useQuery({
    queryKey: bookmarkKeys.page(page),
    queryFn: () => bookmarkService.page(page),
  });
}
export function useBookmarkAction(id: string) {
  const client = useQueryClient();
  const status = useBookmarkStatus(id);
  const mutation = useMutation({
    mutationFn: (saved: boolean) =>
      saved ? bookmarkService.remove(id) : bookmarkService.save(id),
    onSuccess: (nextSaved, previousSaved) => {
      const resolvedSaved =
        typeof nextSaved === "boolean" ? nextSaved : !previousSaved;
      client.setQueryData(bookmarkKeys.status(id), resolvedSaved);
      void client.invalidateQueries({
        predicate: (query) =>
          query.queryKey[0] === "bookmarks" && query.queryKey[1] !== "status",
      });
    },
  });
  return { status, mutation };
}
