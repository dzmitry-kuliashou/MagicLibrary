import { BooksTable } from "./components/BooksTable";
import { LibraryChatPanel } from "./components/LibraryChatPanel";
import { LibraryConversationHistory } from "./components/LibraryConversationHistory";
import { useBooks } from "./hooks/useBooks";
import { useLibraryChat } from "./hooks/useLibraryChat";
import { useLibraryConversationHistory } from "./hooks/useLibraryConversationHistory";

function App() {
  const books = useBooks();
  const chat = useLibraryChat();
  const history = useLibraryConversationHistory();

  return (
    <main className="app-shell">
      <header className="app-header">
        <h1>MagicLibrary</h1>
        <p>Browse your books and ask questions across the library.</p>
      </header>
      <div className="app-content">
        <div className="library-books-column">
          <BooksTable
            books={books.books}
            currentPage={books.currentPage}
            totalPageCount={books.totalPageCount}
            isLoading={books.isLoading}
            isEmpty={books.isEmpty}
            error={books.error}
            onPageChange={books.setPage}
          />
          <LibraryConversationHistory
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
        <LibraryChatPanel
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

export default App;
