import { useCallback } from "react";
import { useQuery } from "@tanstack/react-query";
import {
  listBookConversations,
  type ConversationSummary,
} from "../api/conversationsApi";

const UNKNOWN_ERROR_MESSAGE =
  "An unexpected error occurred while loading conversations.";

export function useBookConversationHistory(bookId: string) {
  const conversationsQuery = useQuery({
    queryKey: ["conversationHistory", "book", bookId],
    queryFn: async ({ signal }) => {
      const conversations = await listBookConversations(bookId, signal);
      return conversations.slice(0, 10);
    },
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

  const conversations: ConversationSummary[] = conversationsQuery.data ?? [];
  return {
    conversations,
    isLoading: conversationsQuery.isFetching,
    error,
    reload,
  };
}
