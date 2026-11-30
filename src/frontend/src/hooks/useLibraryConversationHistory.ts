import { useCallback } from "react";
import { useQuery } from "@tanstack/react-query";
import { listLibraryConversations } from "../api/conversationsApi";

const UNKNOWN_ERROR_MESSAGE =
  "An unexpected error occurred while loading conversations.";

export function useLibraryConversationHistory() {
  const conversationsQuery = useQuery({
    queryKey: ["conversationHistory", "library"],
    queryFn: ({ signal }) => listLibraryConversations(signal),
  });
  const error =
    conversationsQuery.error === null
      ? null
      : conversationsQuery.error instanceof Error
        ? conversationsQuery.error.message
        : UNKNOWN_ERROR_MESSAGE;
  const reload = useCallback(async (): Promise<void> => {
    await conversationsQuery.refetch();
  }, [conversationsQuery.refetch]);

  return {
    conversations: conversationsQuery.data ?? [],
    isLoading: conversationsQuery.isFetching,
    error,
    reload,
  };
}
