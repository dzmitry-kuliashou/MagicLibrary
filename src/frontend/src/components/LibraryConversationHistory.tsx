import { Alert, Button, Group, Loader, Stack, Text } from "@mantine/core";
import type { ConversationSummary } from "../api/conversationsApi";

interface LibraryConversationHistoryProps {
  conversations: ConversationSummary[];
  selectedConversationId: string | null;
  isLoading: boolean;
  error: string | null;
  onSelect: (conversationId: string) => void;
  onRetry: () => void;
}

export function LibraryConversationHistory({
  conversations,
  selectedConversationId,
  isLoading,
  error,
  onSelect,
  onRetry,
}: LibraryConversationHistoryProps) {
  return (
    <section
      className="conversation-history-panel"
      aria-labelledby="conversation-history-heading"
      aria-busy={isLoading}
    >
      <h2 id="conversation-history-heading">Library conversations</h2>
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
        <Text c="dimmed">No library conversations yet.</Text>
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
                  onClick={() => onSelect(conversation.id)}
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
