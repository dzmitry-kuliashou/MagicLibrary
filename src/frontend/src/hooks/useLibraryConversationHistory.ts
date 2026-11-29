import { useCallback, useEffect, useRef, useState } from "react";
import {
  listLibraryConversations,
  type ConversationSummary,
} from "../api/conversationsApi";

const UNKNOWN_ERROR_MESSAGE =
  "An unexpected error occurred while loading conversations.";

export function useLibraryConversationHistory() {
  const [conversations, setConversations] = useState<ConversationSummary[]>([]);
  const [isLoading, setIsLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const requestIdRef = useRef(0);
  const controllerRef = useRef<AbortController | null>(null);

  const reload = useCallback(async (): Promise<void> => {
    const requestId = ++requestIdRef.current;
    controllerRef.current?.abort();
    const controller = new AbortController();
    controllerRef.current = controller;
    setIsLoading(true);
    setError(null);

    try {
      const result = await listLibraryConversations(controller.signal);
      if (requestId === requestIdRef.current) {
        setConversations(result);
      }
    } catch (cause: unknown) {
      if (requestId === requestIdRef.current && !controller.signal.aborted) {
        setError(
          cause instanceof Error ? cause.message : UNKNOWN_ERROR_MESSAGE,
        );
      }
    } finally {
      if (requestId === requestIdRef.current) {
        controllerRef.current = null;
        setIsLoading(false);
      }
    }
  }, []);

  useEffect(() => {
    void reload();

    return () => {
      requestIdRef.current += 1;
      controllerRef.current?.abort();
      controllerRef.current = null;
    };
  }, [reload]);

  return {
    conversations,
    isLoading,
    error,
    reload,
  };
}
