export interface ConversationSummary {
  id: string;
  name: string;
  createdAt: string;
  updatedAt: string;
}

export interface ConversationSourceReference {
  bookId: string;
  bookTitle: string;
  pageNumber: number;
  chunkId: string | null;
}

export interface ConversationMessage {
  role: string;
  status: string;
  content: string;
  sourceReferences: ConversationSourceReference[];
}

export interface Conversation {
  id: string;
  name: string;
  bookId: string | null;
  createdAt: string;
  updatedAt: string;
  messages: ConversationMessage[];
  isLastMessagePending: boolean;
}

export async function listLibraryConversations(
  signal?: AbortSignal,
): Promise<ConversationSummary[]> {
  const response = await fetch("/conversations/library", { signal });
  if (!response.ok) {
    throw new Error(`Failed to load conversations (${response.status}).`);
  }

  return (await response.json()) as ConversationSummary[];
}

export async function listBookConversations(
  bookId: string,
  signal?: AbortSignal,
): Promise<ConversationSummary[]> {
  const response = await fetch(
    `/books/${encodeURIComponent(bookId)}/conversations`,
    { signal },
  );
  if (!response.ok) {
    throw new Error(`Failed to load book conversations (${response.status}).`);
  }

  return (await response.json()) as ConversationSummary[];
}

export async function getConversation(
  conversationId: string,
  signal?: AbortSignal,
): Promise<Conversation> {
  const response = await fetch(
    `/conversations/${encodeURIComponent(conversationId)}`,
    { signal },
  );
  if (!response.ok) {
    throw new Error(`Failed to load conversation (${response.status}).`);
  }

  return (await response.json()) as Conversation;
}
