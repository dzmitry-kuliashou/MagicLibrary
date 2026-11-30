import { Alert, Button, Group, Loader, Text } from "@mantine/core";
import { useCallback, useEffect, useState } from "react";
import { Link, useBlocker, useLocation, useParams } from "react-router-dom";
import { BookMetadataForm } from "../components/BookMetadataForm";
import { ChatPanel } from "../components/ChatPanel";
import { ConversationHistory } from "../components/ConversationHistory";
import { useBook } from "../hooks/useBook";
import { useBookConversationHistory } from "../hooks/useBookConversationHistory";
import { useLibraryChat } from "../hooks/useLibraryChat";

export function BookDetailsPage() {
  const { bookId } = useParams();
  const { search } = useLocation();
  const booksListPath = `/${search}`;

  if (bookId === undefined) {
    return (
      <main className="app-shell">
        <Alert color="red" title="Book not found" role="alert">
          No book was selected.
        </Alert>
        <Button component={Link} to={booksListPath} variant="default">
          Back to books
        </Button>
      </main>
    );
  }

  return (
    <BookDetailsContent
      bookId={bookId}
      booksListPath={booksListPath}
    />
  );
}

interface BookDetailsContentProps {
  bookId: string;
  booksListPath: string;
}

function BookDetailsContent({
  bookId,
  booksListPath,
}: BookDetailsContentProps) {
  const {
    book,
    isLoading,
    error,
    isUpdating,
    updateError,
    updateMetadata,
  } = useBook(bookId);
  const history = useBookConversationHistory(bookId);
  const chat = useLibraryChat(bookId);
  const [hasUnsavedChanges, setHasUnsavedChanges] = useState(false);
  const onUnsavedChangesChange = useCallback((hasChanges: boolean) => {
    setHasUnsavedChanges(hasChanges);
  }, []);
  const blocker = useBlocker(hasUnsavedChanges);

  useEffect(() => {
    setHasUnsavedChanges(false);
  }, [bookId]);

  useEffect(() => {
    if (!hasUnsavedChanges) {
      return;
    }

    const handleBeforeUnload = (event: BeforeUnloadEvent) => {
      event.preventDefault();
      event.returnValue = "";
    };

    window.addEventListener("beforeunload", handleBeforeUnload);
    return () => {
      window.removeEventListener("beforeunload", handleBeforeUnload);
    };
  }, [hasUnsavedChanges]);

  useEffect(() => {
    if (blocker.state === "blocked") {
      if (window.confirm("You have unsaved changes. Leave this page?")) {
        blocker.proceed();
      } else {
        blocker.reset();
      }
    }
  }, [blocker]);

  return (
    <main className="app-shell">
      <header className="app-header">
        <Button
          component={Link}
          to={booksListPath}
          variant="default"
        >
          Back to books
        </Button>
        <h1>Book details</h1>
      </header>
      <div className="app-content">
        <div className="library-books-column">
          {isLoading ? (
            <Group justify="center" py="xl" role="status">
              <Loader size="sm" />
              <Text>Loading book...</Text>
            </Group>
          ) : error !== null ? (
            <Alert color="red" title="Unable to load book" role="alert">
              {error}
            </Alert>
          ) : book === null ? (
            <Alert color="red" title="Unable to load book" role="alert">
              The requested book could not be loaded.
            </Alert>
          ) : (
            <BookMetadataForm
              key={book.id}
              book={book}
              isUpdating={isUpdating}
              updateError={updateError}
              onSave={updateMetadata}
              onUnsavedChangesChange={onUnsavedChangesChange}
            />
          )}
          <ConversationHistory
            scope="book"
            conversations={history.conversations}
            selectedConversationId={chat.conversationId}
            isLoading={history.isLoading}
            error={history.error}
            onSelect={(conversationId) => {
              void chat.loadConversation(conversationId);
            }}
            onRetry={() => {
              void history.reload();
            }}
          />
        </div>
        <ChatPanel
          key={bookId}
          scope="book"
          messages={chat.messages}
          thinking={chat.thinking}
          isProcessing={chat.isProcessing}
          isLoadingConversation={chat.isLoadingConversation}
          error={chat.error}
          sendMessage={chat.sendMessage}
          startNewSession={chat.startNewSession}
          onActivity={() => {
            void history.reload();
          }}
        />
      </div>
    </main>
  );
}
