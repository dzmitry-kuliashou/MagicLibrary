import { useEffect, useRef, useState } from "react";
import {
  useMutation,
  useQueryClient,
  type QueryKey,
} from "@tanstack/react-query";
import {
  getConversation,
  type Conversation,
} from "../api/conversationsApi";
import { streamChat } from "../api/chatApi";

export interface LibraryChatMessage {
  id: string;
  role: "user" | "assistant";
  content: string;
}

interface ChatSubmissionVariables {
  message: string;
  conversationId: string | null;
  bookId: string | null;
  requestId: number;
  controller: AbortController;
  userMessageId: string;
  assistantMessageId: string;
  onAccepted: () => void;
}

const UNKNOWN_ERROR_MESSAGE = "An unexpected error occurred while sending the message.";
const UNKNOWN_CONVERSATION_ERROR_MESSAGE =
  "An unexpected error occurred while loading the conversation.";

function getConversationHistoryQueryKey(bookId: string | null): QueryKey {
  return bookId === null
    ? ["conversationHistory", "library"]
    : ["conversationHistory", "book", bookId];
}

function toLibraryChatMessages(conversation: Conversation): LibraryChatMessage[] {
  return conversation.messages.flatMap((message, index) => {
    const role = message.role.toLowerCase();
    if (role === "system" || message.content.length === 0) {
      return [];
    }

    if (role !== "user" && role !== "assistant") {
      throw new Error(`Unsupported conversation message role: ${message.role}.`);
    }

    return [{
      id: `${conversation.id}-${index}`,
      role,
      content: message.content,
    }];
  });
}

export function useLibraryChat(bookId: string | null = null) {
  const queryClient = useQueryClient();
  const [stateBookId, setStateBookId] = useState(bookId);
  const [conversationId, setConversationId] = useState<string | null>(null);
  const [messages, setMessages] = useState<LibraryChatMessage[]>([]);
  const [thinking, setThinking] = useState("");
  const [isProcessing, setIsProcessing] = useState(false);
  const [isLoadingConversation, setIsLoadingConversation] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const conversationIdRef = useRef<string | null>(null);
  const controllerRef = useRef<AbortController | null>(null);
  const isProcessingRef = useRef(false);
  const isLoadingConversationRef = useRef(false);
  const requestIdRef = useRef(0);
  const conversationQueryKeyRef = useRef<QueryKey | null>(null);
  const activeBookIdRef = useRef(bookId);
  const currentBookIdRef = useRef(bookId);
  currentBookIdRef.current = bookId;

  const streamMutation = useMutation<string, Error, ChatSubmissionVariables>({
    mutationFn: async (variables) => {
      const {
        message,
        conversationId: requestedConversationId,
        bookId: requestedBookId,
        requestId,
        controller,
        userMessageId,
        assistantMessageId,
        onAccepted,
      } = variables;
      let responseAccepted = false;
      let responseConversationId: string | null = null;
      const isCurrentRequest = () =>
        requestId === requestIdRef.current &&
        !controller.signal.aborted &&
        activeBookIdRef.current === requestedBookId &&
        currentBookIdRef.current === requestedBookId;

      try {
        await streamChat(
          message,
          requestedConversationId,
          {
            onConversationId: (id) => {
              if (!isCurrentRequest()) {
                return;
              }

              if (responseAccepted) {
                throw new Error("The chat stream sent more than one status event.");
              }

              responseAccepted = true;
              responseConversationId = id;
              conversationIdRef.current = id;
              setConversationId(id);
              setMessages((currentMessages) => [
                ...currentMessages,
                { id: userMessageId, role: "user", content: message },
                { id: assistantMessageId, role: "assistant", content: "" },
              ]);
              const conversationQueryKey: QueryKey = [
                "conversation",
                id,
                requestedBookId,
              ];
              void queryClient.invalidateQueries({
                queryKey: conversationQueryKey,
                exact: true,
                refetchType: "none",
              });
              void queryClient.invalidateQueries({
                queryKey: getConversationHistoryQueryKey(requestedBookId),
                refetchType: "none",
              });
              onAccepted();
            },
            onThinkingDelta: (delta) => {
              if (!isCurrentRequest()) {
                return;
              }

              if (!responseAccepted) {
                throw new Error("The chat stream sent thinking before its status event.");
              }

              setThinking((currentThinking) => currentThinking + delta);
            },
            onTextDelta: (delta) => {
              if (!isCurrentRequest()) {
                return;
              }

              if (!responseAccepted) {
                throw new Error("The chat stream sent text before its status event.");
              }

              setMessages((currentMessages) =>
                currentMessages.map((chatMessage) =>
                  chatMessage.id === assistantMessageId
                    ? { ...chatMessage, content: chatMessage.content + delta }
                    : chatMessage,
                ),
              );
            },
          },
          controller.signal,
          requestedBookId,
        );

        if (!isCurrentRequest()) {
          throw new Error("The chat request was superseded.");
        }

        if (!responseAccepted || responseConversationId === null) {
          throw new Error("The chat stream completed without a status event.");
        }

        setMessages((currentMessages) =>
          currentMessages.filter(
            (chatMessage) =>
              chatMessage.id !== assistantMessageId ||
              chatMessage.content.length > 0,
          ),
        );

        return responseConversationId;
      } catch (cause: unknown) {
        if (isCurrentRequest() && responseAccepted) {
          setMessages((currentMessages) =>
            currentMessages.filter(
              (chatMessage) =>
                chatMessage.id !== assistantMessageId ||
                chatMessage.content.length > 0,
            ),
          );
        }

        throw cause;
      }
    },
    onSuccess: (conversationId, variables) => {
      if (
        variables.controller.signal.aborted ||
        variables.requestId !== requestIdRef.current ||
        activeBookIdRef.current !== variables.bookId ||
        currentBookIdRef.current !== variables.bookId
      ) {
        return;
      }

      const conversationQueryKey: QueryKey = [
        "conversation",
        conversationId,
        variables.bookId,
      ];
      void queryClient.invalidateQueries({
        queryKey: conversationQueryKey,
        exact: true,
      });
      void queryClient.invalidateQueries({
        queryKey: getConversationHistoryQueryKey(variables.bookId),
      });
    },
  });

  const startNewSession = () => {
    requestIdRef.current += 1;
    controllerRef.current?.abort();
    controllerRef.current = null;
    const conversationQueryKey = conversationQueryKeyRef.current;
    conversationQueryKeyRef.current = null;
    if (conversationQueryKey !== null) {
      void queryClient.cancelQueries({
        queryKey: conversationQueryKey,
        exact: true,
      });
    }

    conversationIdRef.current = null;
    isProcessingRef.current = false;
    isLoadingConversationRef.current = false;
    setConversationId(null);
    setMessages([]);
    setThinking("");
    setIsProcessing(false);
    setIsLoadingConversation(false);
    setError(null);
  };

  const loadConversation = async (conversationId: string): Promise<void> => {
    if (
      activeBookIdRef.current !== bookId ||
      currentBookIdRef.current !== bookId
    ) {
      return;
    }

    const requestId = ++requestIdRef.current;
    controllerRef.current?.abort();
    controllerRef.current = null;
    const queryKey: QueryKey = ["conversation", conversationId, bookId];
    const previousQueryKey = conversationQueryKeyRef.current;
    conversationQueryKeyRef.current = queryKey;
    isProcessingRef.current = false;
    setIsProcessing(false);
    isLoadingConversationRef.current = true;
    setIsLoadingConversation(true);
    setThinking("");
    setError(null);

    try {
      if (previousQueryKey !== null) {
        await queryClient.cancelQueries({
          queryKey: previousQueryKey,
          exact: true,
        });
      }

      if (requestId !== requestIdRef.current) {
        return;
      }

      const conversation = await queryClient.fetchQuery({
        queryKey,
        queryFn: async ({ signal }) => {
          const restoredConversation = await getConversation(
            conversationId,
            signal,
          );
          if (restoredConversation.id !== conversationId) {
            throw new Error("The requested conversation could not be loaded.");
          }

          if (restoredConversation.bookId !== bookId) {
            throw new Error(
              bookId === null
                ? "Only library-wide conversations can be opened here."
                : "This conversation belongs to a different book.",
            );
          }

          return restoredConversation;
        },
      });
      if (
        requestId !== requestIdRef.current ||
        activeBookIdRef.current !== bookId ||
        currentBookIdRef.current !== bookId
      ) {
        return;
      }

      const restoredMessages = toLibraryChatMessages(conversation);
      conversationIdRef.current = conversation.id;
      setConversationId(conversation.id);
      setMessages(restoredMessages);
    } catch (cause: unknown) {
      if (
        requestId === requestIdRef.current &&
        activeBookIdRef.current === bookId &&
        currentBookIdRef.current === bookId
      ) {
        setError(
          cause instanceof Error
            ? cause.message
            : UNKNOWN_CONVERSATION_ERROR_MESSAGE,
        );
      }
    } finally {
      if (
        requestId === requestIdRef.current &&
        activeBookIdRef.current === bookId &&
        currentBookIdRef.current === bookId
      ) {
        conversationQueryKeyRef.current = null;
        isLoadingConversationRef.current = false;
        setIsLoadingConversation(false);
      }
    }
  };

  const sendMessage = async (
    message: string,
    onAccepted: () => void,
  ): Promise<void> => {
    const trimmedMessage = message.trim();
    if (
      trimmedMessage.length === 0 ||
      isProcessingRef.current ||
      isLoadingConversationRef.current ||
      activeBookIdRef.current !== bookId ||
      currentBookIdRef.current !== bookId
    ) {
      return;
    }

    isProcessingRef.current = true;
    setIsProcessing(true);
    setThinking("");
    setError(null);

    const requestId = ++requestIdRef.current;
    const controller = new AbortController();
    controllerRef.current = controller;
    const userMessageId = `${requestId}-user`;
    const assistantMessageId = `${requestId}-assistant`;

    const isCurrentRequest = () =>
      requestId === requestIdRef.current &&
      !controller.signal.aborted &&
      activeBookIdRef.current === bookId &&
      currentBookIdRef.current === bookId;

    try {
      await streamMutation.mutateAsync({
        message: trimmedMessage,
        conversationId: conversationIdRef.current,
        bookId,
        requestId,
        controller,
        userMessageId,
        assistantMessageId,
        onAccepted,
      });
    } catch (cause: unknown) {
      if (isCurrentRequest()) {
        setError(
          cause instanceof Error ? cause.message : UNKNOWN_ERROR_MESSAGE,
        );
      }
    } finally {
      if (isCurrentRequest()) {
        controllerRef.current = null;
        isProcessingRef.current = false;
        setIsProcessing(false);
      }
    }
  };

  useEffect(() => {
    activeBookIdRef.current = bookId;
    setStateBookId(bookId);
    requestIdRef.current += 1;
    controllerRef.current?.abort();
    controllerRef.current = null;
    conversationIdRef.current = null;
    isProcessingRef.current = false;
    isLoadingConversationRef.current = false;
    setConversationId(null);
    setMessages([]);
    setThinking("");
    setIsProcessing(false);
    setIsLoadingConversation(false);
    setError(null);

    return () => {
      requestIdRef.current += 1;
      controllerRef.current?.abort();
      controllerRef.current = null;
      const conversationQueryKey = conversationQueryKeyRef.current;
      conversationQueryKeyRef.current = null;
      if (conversationQueryKey !== null) {
        void queryClient.cancelQueries({
          queryKey: conversationQueryKey,
          exact: true,
        });
      }
    };
  }, [bookId, queryClient]);

  const isCurrentScope = stateBookId === bookId;

  return {
    conversationId: isCurrentScope ? conversationId : null,
    messages: isCurrentScope ? messages : [],
    thinking: isCurrentScope ? thinking : "",
    isProcessing: isCurrentScope && isProcessing,
    isLoadingConversation: !isCurrentScope || isLoadingConversation,
    error: isCurrentScope ? error : null,
    sendMessage,
    loadConversation,
    startNewSession,
  };
}
