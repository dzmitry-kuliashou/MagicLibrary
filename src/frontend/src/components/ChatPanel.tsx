import {
  Alert,
  Button,
  Group,
  Stack,
  Text,
  Textarea,
} from "@mantine/core";
import { useEffect, useRef, useState } from "react";
import type { FormEvent, KeyboardEvent } from "react";
import ReactMarkdown from "react-markdown";
import type { LibraryChatMessage } from "../hooks/useLibraryChat";

interface ChatPanelProps {
  scope?: "library" | "book";
  messages: LibraryChatMessage[];
  thinking: string;
  isProcessing: boolean;
  isLoadingConversation: boolean;
  error: string | null;
  sendMessage: (
    message: string,
    onAccepted: () => void,
  ) => Promise<void>;
  startNewSession: () => void;
  onActivity: () => void;
}

export function ChatPanel({
  scope = "library",
  messages,
  thinking,
  isProcessing,
  isLoadingConversation,
  error,
  sendMessage,
  startNewSession,
  onActivity,
}: ChatPanelProps) {
  const isBookScope = scope === "book";
  const headingId = isBookScope ? "book-chat-heading" : "library-chat-heading";
  const [draft, setDraft] = useState("");
  const thinkingViewportRef = useRef<HTMLDivElement>(null);
  const messagesViewportRef = useRef<HTMLDivElement>(null);
  const shouldAutoScrollThinkingRef = useRef(true);
  const isBusy = isProcessing || isLoadingConversation;

  useEffect(() => {
    if (thinking.length === 0) {
      shouldAutoScrollThinkingRef.current = true;
    }

    if (shouldAutoScrollThinkingRef.current && thinkingViewportRef.current !== null) {
      thinkingViewportRef.current.scrollTop = thinkingViewportRef.current.scrollHeight;
    }
  }, [thinking]);

  useEffect(() => {
    if (messagesViewportRef.current !== null) {
      messagesViewportRef.current.scrollTop = messagesViewportRef.current.scrollHeight;
    }
  }, [messages]);

  const submitMessage = () => {
    if (draft.trim().length === 0 || isBusy) {
      return;
    }

    void sendMessage(draft, () => {
      setDraft("");
      onActivity();
    });
  };

  const handleSubmit = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    submitMessage();
  };

  const handleInputKeyDown = (event: KeyboardEvent<HTMLTextAreaElement>) => {
    if (
      event.key === "Enter" &&
      !event.shiftKey &&
      !event.nativeEvent.isComposing
    ) {
      event.preventDefault();
      submitMessage();
    }
  };

  const handleThinkingScroll = () => {
    const viewport = thinkingViewportRef.current;
    if (viewport === null) {
      return;
    }

    const distanceFromBottom =
      viewport.scrollHeight - viewport.scrollTop - viewport.clientHeight;
    shouldAutoScrollThinkingRef.current = distanceFromBottom < 24;
  };

  const handleNewSession = () => {
    startNewSession();
    setDraft("");
  };

  return (
    <section
      className="chat-panel"
      aria-labelledby={headingId}
      aria-busy={isBusy}
    >
      <Group justify="space-between" align="flex-start">
        <div>
          <h2 id={headingId}>{isBookScope ? "Book chat" : "Library chat"}</h2>
          <Text size="sm" c="dimmed">
            {isBookScope
              ? "Ask questions about this book."
              : "Ask questions across your book library."}
          </Text>
        </div>
        <Button variant="default" onClick={handleNewSession}>
          New session
        </Button>
      </Group>

      {isLoadingConversation && (
        <Text size="sm" c="dimmed" role="status">
          Loading conversation...
        </Text>
      )}

      <div
        ref={messagesViewportRef}
        className="chat-messages"
        role="log"
        aria-label="Conversation messages"
        aria-live="polite"
      >
        {messages.length === 0 ? (
          <Text c="dimmed">Your conversation will appear here.</Text>
        ) : (
          messages.map((message, index) => (
            <article
              key={message.id}
              className={`chat-message chat-message--${message.role}`}
            >
              <Text size="xs" fw={600} c="dimmed">
                {message.role === "user" ? "You" : "Assistant"}
              </Text>
              <div className="chat-message-content">
                {message.role === "assistant" ? (
                  message.content.length > 0 ? (
                    <ReactMarkdown>{message.content}</ReactMarkdown>
                  ) : isProcessing && index === messages.length - 1 ? (
                    <Text size="sm" c="dimmed">
                      Preparing answer...
                    </Text>
                  ) : null
                ) : (
                  <p>{message.content}</p>
                )}
              </div>
            </article>
          ))
        )}
      </div>

      <Stack gap="xs" className="thinking-panel">
        <Text size="xs" fw={600} c="dimmed">
          Thinking
        </Text>
        <div
          ref={thinkingViewportRef}
          className="thinking-viewport"
          role="log"
          aria-label="Assistant thinking"
          aria-live="polite"
          onScroll={handleThinkingScroll}
        >
          {thinking.length > 0 ? thinking : isProcessing ? "Waiting for thinking..." : "No active thinking."}
        </div>
      </Stack>

      {error !== null && (
        <Alert color="red" title="Chat request failed" role="alert">
          {error}
        </Alert>
      )}

      <form className="chat-composer" onSubmit={handleSubmit}>
        <Textarea
          label="Message"
          placeholder={
            isBookScope
              ? "Ask a question about this book..."
              : "Ask a question about your library..."
          }
          value={draft}
          onChange={(event) => setDraft(event.currentTarget.value)}
          onKeyDown={handleInputKeyDown}
          disabled={isBusy}
          autosize
          minRows={2}
          maxRows={6}
        />
        <Group justify="flex-end">
          <Button
            type="submit"
            disabled={isBusy || draft.trim().length === 0}
          >
            {isProcessing
              ? "Sending..."
              : isLoadingConversation
                ? "Loading..."
                : "Send"}
          </Button>
        </Group>
      </form>
    </section>
  );
}
