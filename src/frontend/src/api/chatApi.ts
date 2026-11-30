export interface ChatStreamCallbacks {
  onConversationId: (conversationId: string) => void;
  onThinkingDelta: (delta: string) => void;
  onTextDelta: (delta: string) => void;
}

interface ServerSentEvent {
  name: string;
  data: string;
}

export async function streamChat(
  message: string,
  conversationId: string | null,
  callbacks: ChatStreamCallbacks,
  signal: AbortSignal,
  bookId: string | null = null,
): Promise<void> {
  const response = await fetch("/librarychat", {
    method: "POST",
    headers: {
      Accept: "text/event-stream",
      "Content-Type": "application/json",
    },
    body: JSON.stringify({
      conversationId,
      message,
      bookId,
    }),
    signal,
  });
  if (!response.ok) {
    throw new Error(`Chat request failed (${response.status}).`);
  }

  if (response.body === null) {
    throw new Error("The chat response did not contain a stream.");
  }

  const reader = response.body.getReader();
  const decoder = new TextDecoder();
  let buffer = "";
  let isCompleted = false;
  let streamError: Error | null = null;

  const dispatchFrame = (frame: string): void => {
    const event = parseServerSentEvent(frame);
    if (event === null || isCompleted || streamError !== null) {
      return;
    }

    try {
      switch (event.name) {
        case "status":
          callbacks.onConversationId(parseConversationId(event.data));
          break;
        case "thinking":
          callbacks.onThinkingDelta(parseDelta(event));
          break;
        case "text":
          callbacks.onTextDelta(parseDelta(event));
          break;
        case "completed":
          isCompleted = true;
          break;
        case "error":
          throw new Error(parseErrorMessage(event.data));
        default:
          throw new Error(`Unsupported chat event: ${event.name}.`);
      }
    } catch (cause: unknown) {
      streamError =
        cause instanceof Error
          ? cause
          : new Error("An unexpected error occurred while reading the chat stream.");
    }
  };

  try {
    while (true) {
      const { done, value } = await reader.read();
      buffer += done ? decoder.decode() : decoder.decode(value, { stream: true });

      while (true) {
        const separator = /\r?\n\r?\n/.exec(buffer);
        if (separator === null) {
          break;
        }

        dispatchFrame(buffer.slice(0, separator.index));
        buffer = buffer.slice(separator.index + separator[0].length);
      }

      if (done) {
        if (buffer.trim().length > 0) {
          dispatchFrame(buffer);
        }

        break;
      }
    }
  } finally {
    reader.releaseLock();
  }

  if (streamError !== null) {
    throw streamError;
  }

  if (!isCompleted) {
    throw new Error("The chat stream ended before completion.");
  }
}

function parseServerSentEvent(frame: string): ServerSentEvent | null {
  let name = "message";
  const data: string[] = [];

  for (const line of frame.split(/\r\n|\r|\n/)) {
    if (line.length === 0 || line.startsWith(":")) {
      continue;
    }

    const separatorIndex = line.indexOf(":");
    const field = separatorIndex < 0 ? line : line.slice(0, separatorIndex);
    let value = separatorIndex < 0 ? "" : line.slice(separatorIndex + 1);
    if (value.startsWith(" ")) {
      value = value.slice(1);
    }

    if (field === "event") {
      name = value;
    } else if (field === "data") {
      data.push(value);
    }
  }

  if (data.length === 0 && name === "message") {
    return null;
  }

  return { name, data: data.join("\n") };
}

function parseConversationId(data: string): string {
  const payload = parseJsonPayload(data, "status");
  if (!isJsonObject(payload) || typeof payload.conversationId !== "string") {
    throw new Error("The status event did not contain a conversation ID.");
  }

  return payload.conversationId;
}

function parseDelta(event: ServerSentEvent): string {
  const payload = parseJsonPayload(event.data, event.name);
  if (!isJsonObject(payload) || typeof payload.delta !== "string") {
    throw new Error(`The ${event.name} event did not contain a text delta.`);
  }

  return payload.delta;
}

function parseErrorMessage(data: string): string {
  const payload = parseJsonPayload(data, "error");
  if (!isJsonObject(payload) || typeof payload.message !== "string") {
    throw new Error("The error event did not contain a message.");
  }

  return payload.message;
}

function parseJsonPayload(data: string, eventName: string): unknown {
  try {
    const payload: unknown = JSON.parse(data);
    return payload;
  } catch {
    throw new Error(`The ${eventName} event did not contain valid JSON.`);
  }
}

function isJsonObject(value: unknown): value is Record<string, unknown> {
  return typeof value === "object" && value !== null && !Array.isArray(value);
}
