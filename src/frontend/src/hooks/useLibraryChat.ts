import { useEffect, useRef, useState } from "react";
import { streamLibraryChat } from "../api/libraryChatApi";

export interface LibraryChatMessage {
  id: string;
  role: "user" | "assistant";
  content: string;
}

const UNKNOWN_ERROR_MESSAGE = "An unexpected error occurred while sending the message.";

export function useLibraryChat() {
  const [conversationId, setConversationId] = useState<string | null>(null);
  const [messages, setMessages] = useState<LibraryChatMessage[]>([]);
  const [thinking, setThinking] = useState("");
  const [isProcessing, setIsProcessing] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const conversationIdRef = useRef<string | null>(null);
  const controllerRef = useRef<AbortController | null>(null);
  const isProcessingRef = useRef(false);
  const requestIdRef = useRef(0);

  const startNewSession = () => {
    requestIdRef.current += 1;
    controllerRef.current?.abort();
    controllerRef.current = null;
    conversationIdRef.current = null;
    isProcessingRef.current = false;
    setConversationId(null);
    setMessages([]);
    setThinking("");
    setIsProcessing(false);
    setError(null);
  };

  const sendMessage = async (
    message: string,
    onAccepted: () => void,
  ): Promise<void> => {
    const trimmedMessage = message.trim();
    if (trimmedMessage.length === 0 || isProcessingRef.current) {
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
    let responseAccepted = false;

    const isCurrentRequest = () =>
      requestId === requestIdRef.current && !controller.signal.aborted;

    try {
      await streamLibraryChat(
        trimmedMessage,
        conversationIdRef.current,
        {
          onConversationId: (id) => {
            if (!isCurrentRequest()) {
              return;
            }

            if (responseAccepted) {
              throw new Error("The chat stream sent more than one status event.");
            }

            responseAccepted = true;
            conversationIdRef.current = id;
            setConversationId(id);
            setMessages((currentMessages) => [
              ...currentMessages,
              { id: userMessageId, role: "user", content: trimmedMessage },
              { id: assistantMessageId, role: "assistant", content: "" },
            ]);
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
      );

      if (!responseAccepted) {
        throw new Error("The chat stream completed without a status event.");
      }

      setMessages((currentMessages) =>
        currentMessages.filter(
          (chatMessage) =>
            chatMessage.id !== assistantMessageId || chatMessage.content.length > 0,
        ),
      );
    } catch (cause: unknown) {
      if (isCurrentRequest()) {
        if (responseAccepted) {
          setMessages((currentMessages) =>
            currentMessages.filter(
              (chatMessage) =>
                chatMessage.id !== assistantMessageId || chatMessage.content.length > 0,
            ),
          );
        }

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

  useEffect(
    () => () => {
      requestIdRef.current += 1;
      controllerRef.current?.abort();
    },
    [],
  );

  return {
    conversationId,
    messages,
    thinking,
    isProcessing,
    error,
    sendMessage,
    startNewSession,
  };
}
