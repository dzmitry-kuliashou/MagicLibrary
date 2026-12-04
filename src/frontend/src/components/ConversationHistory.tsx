import { Alert, Button, Group, Loader, Stack, Text } from "@mantine/core";
import type { ConversationSummary } from "../api/conversationsApi";

interface ConversationHistoryProps {
  scope?: "library" | "book";
  conversations: ConversationSummary[];
  selectedConversationId: string | null;
  isLoading: boolean;
  isDisabled: boolean;
  error: string | null;
  onSelect: (conversationId: string) => void;
  onRetry: () => void;
}

export function ConversationHistory({
  scope = "library",
  conversations,
  selectedConversationId,
  isLoading,
  isDisabled,
  error,
  onSelect,
  onRetry,
}: ConversationHistoryProps) {
  const isBookScope = scope === "book";
  const headingId = isBookScope
    ? "book-conversation-history-heading"
    : "library-conversation-history-heading";

  return (
    <section
      className="conversation-history-panel"
      aria-labelledby={headingId}
      aria-busy={isLoading}
    >
      <h2 id={headingId}>
        {isBookScope ? "Book conversations" : "Library conversations"}
      </h2>
      {isLoading ? (
        <Group justify="center" py="xl" role="status">
          <Loader size="sm" />
          <Text>Loading conversations...</Text>
        </Group>
      ) : error !== null ? (
        <Stack gap="sm">
          <Alert color="red" title="Unable to load conversations" role="alert">
            {error}
          </Alert>
          <Button variant="default" onClick={onRetry}>
            Retry
          </Button>
        </Stack>
      ) : conversations.length === 0 ? (
        <Text c="dimmed">
          {isBookScope
            ? "No conversations for this book yet."
            : "No library conversations yet."}
        </Text>
      ) : (
        <ul className="conversation-history-list">
          {conversations.map((conversation) => {
            const isSelected = conversation.id === selectedConversationId;

            return (
              <li key={conversation.id}>
                <Button
                  className="conversation-history-item"
                  variant={isSelected ? "light" : "default"}
                  fullWidth
                  justify="space-between"
                  aria-pressed={isSelected}
                  disabled={isDisabled}
                  onClick={() => {
                    if (!isDisabled) {
                      onSelect(conversation.id);
                    }
                  }}
                >
                  <span>{conversation.name}</span>
                  <Text component="time" size="xs" c="dimmed" dateTime={conversation.updatedAt}>
                    {new Date(conversation.updatedAt).toLocaleString()}
                  </Text>
                </Button>
              </li>
            );
          })}
        </ul>
      )}
    </section>
  );
}
