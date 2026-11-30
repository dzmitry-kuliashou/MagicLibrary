import { useCallback, useEffect, useRef, useState } from "react";
import {
  listBookConversations,
  type ConversationSummary,
} from "../api/conversationsApi";

const UNKNOWN_ERROR_MESSAGE =
  "An unexpected error occurred while loading conversations.";

interface ConversationHistoryState {
  bookId: string;
  conversations: ConversationSummary[];
  isLoading: boolean;
  error: string | null;
}

export function useBookConversationHistory(bookId: string) {
  const [state, setState] = useState<ConversationHistoryState>({
    bookId,
    conversations: [],
    isLoading: true,
    error: null,
  });
  const currentBookIdRef = useRef(bookId);
  const requestIdRef = useRef(0);
  const controllerRef = useRef<AbortController | null>(null);
  currentBookIdRef.current = bookId;

  const reload = useCallback(async (): Promise<void> => {
    const requestId = ++requestIdRef.current;
    controllerRef.current?.abort();
    const controller = new AbortController();
    controllerRef.current = controller;
    setState((current) =>
      current.bookId === bookId
        ? { ...current, isLoading: true, error: null }
        : { bookId, conversations: [], isLoading: true, error: null },
    );

    try {
      const conversations = await listBookConversations(
        bookId,
        controller.signal,
      );
      if (
        requestId === requestIdRef.current &&
        currentBookIdRef.current === bookId
      ) {
        setState((current) =>
          current.bookId === bookId
            ? { ...current, conversations: conversations.slice(0, 10) }
            : current,
        );
      }
    } catch (cause: unknown) {
      if (
        requestId === requestIdRef.current &&
        currentBookIdRef.current === bookId &&
        !controller.signal.aborted
      ) {
        setState((current) =>
          current.bookId === bookId
            ? {
                ...current,
                error:
                  cause instanceof Error
                    ? cause.message
                    : UNKNOWN_ERROR_MESSAGE,
              }
            : current,
        );
      }
    } finally {
      if (
        requestId === requestIdRef.current &&
        currentBookIdRef.current === bookId
      ) {
        controllerRef.current = null;
        setState((current) =>
          current.bookId === bookId
            ? { ...current, isLoading: false }
            : current,
        );
      }
    }
  }, [bookId]);

  useEffect(() => {
    void reload();

    return () => {
      requestIdRef.current += 1;
      controllerRef.current?.abort();
      controllerRef.current = null;
    };
  }, [reload]);

  return {
    conversations:
      state.bookId === bookId ? state.conversations : [],
    isLoading: state.bookId !== bookId || state.isLoading,
    error: state.bookId === bookId ? state.error : null,
    reload,
  };
}
