import { BooksTable } from "./components/BooksTable";
import { LibraryChatPanel } from "./components/LibraryChatPanel";
import { useBooks } from "./hooks/useBooks";

function App() {
  const books = useBooks();

  return (
    <main className="app-shell">
      <header className="app-header">
        <h1>MagicLibrary</h1>
        <p>Browse your books and ask questions across the library.</p>
      </header>
      <div className="app-content">
        <BooksTable
          books={books.books}
          currentPage={books.currentPage}
          totalPageCount={books.totalPageCount}
          isLoading={books.isLoading}
          isEmpty={books.isEmpty}
          error={books.error}
          onPageChange={books.setPage}
        />
        <LibraryChatPanel />
      </div>
    </main>
  );
}

export default App;
