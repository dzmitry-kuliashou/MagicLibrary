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
import { useLibraryChat } from "../hooks/useLibraryChat";

export function LibraryChatPanel() {
  const {
    messages,
    thinking,
    isProcessing,
    error,
    sendMessage,
    startNewSession,
  } = useLibraryChat();
  const [draft, setDraft] = useState("");
  const thinkingViewportRef = useRef<HTMLDivElement>(null);
  const messagesViewportRef = useRef<HTMLDivElement>(null);
  const shouldAutoScrollThinkingRef = useRef(true);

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
    if (draft.trim().length === 0 || isProcessing) {
      return;
    }

    void sendMessage(draft, () => setDraft(""));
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
    <section className="chat-panel" aria-labelledby="library-chat-heading">
      <Group justify="space-between" align="flex-start">
        <div>
          <h2 id="library-chat-heading">Library chat</h2>
          <Text size="sm" c="dimmed">
            Ask questions across your book library.
          </Text>
        </div>
        <Button variant="default" onClick={handleNewSession}>
          New session
        </Button>
      </Group>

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
          placeholder="Ask a question about your library..."
          value={draft}
          onChange={(event) => setDraft(event.currentTarget.value)}
          onKeyDown={handleInputKeyDown}
          disabled={isProcessing}
          autosize
          minRows={2}
          maxRows={6}
        />
        <Group justify="flex-end">
          <Button
            type="submit"
            disabled={isProcessing || draft.trim().length === 0}
          >
            {isProcessing ? "Sending..." : "Send"}
          </Button>
        </Group>
      </form>
    </section>
  );
}
