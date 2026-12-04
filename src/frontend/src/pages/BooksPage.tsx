import { Alert } from "@mantine/core";
import { BooksTable } from "../components/BooksTable";
import { ChatPanel } from "../components/ChatPanel";
import { ConversationHistory } from "../components/ConversationHistory";
import { IndexingJobMask } from "../components/IndexingJobMask";
import { useBooks } from "../hooks/useBooks";
import { useLibraryChat } from "../hooks/useLibraryChat";
import { useLibraryConversationHistory } from "../hooks/useLibraryConversationHistory";
import { useIndexingJob } from "../hooks/useIndexingJob";

export function BooksPage() {
  const books = useBooks();
  const chat = useLibraryChat();
  const history = useLibraryConversationHistory();
  const indexing = useIndexingJob(null);
  const isChatBusy = chat.isProcessing || chat.isLoadingConversation;

  return (
    <main className="app-shell">
      <header className="app-header">
        <h1>MagicLibrary</h1>
        <p>Browse your books and ask questions across the library.</p>
      </header>
      <div className="indexing-job-notices">
        {indexing.startError !== null && (
          <Alert color="red" title="Unable to start indexing" role="alert">
            {indexing.startError}
          </Alert>
        )}
        {indexing.matchingJob?.status === "Failed" && (
          <Alert color="red" title="Library indexing failed" role="alert">
            {indexing.matchingJob.failureMessage ?? "The indexing job failed."}
          </Alert>
        )}
      </div>
      <div className="app-content" aria-busy={indexing.isMatchingJobActive}>
        <div className="library-books-column">
          <div className="indexing-mask-container">
            <BooksTable
              books={books.books}
              currentPage={books.currentPage}
              totalPageCount={books.totalPageCount}
              isLoading={books.isLoading}
              isEmpty={books.isEmpty}
              error={books.error}
              onPageChange={books.setPage}
              isNavigationDisabled={isChatBusy}
              isIndexingDisabled={indexing.isStartDisabled}
              isIndexingPending={indexing.isStartPending}
              onStartIndexing={indexing.start}
              otherScopeJob={
                indexing.isOtherScopeJobRunning
                  ? indexing.globalRunningJob
                  : null
              }
              runningJobError={indexing.runningJobError}
              onRetryRunningJobCheck={indexing.retryRunningJobCheck}
            />
          </div>
          <ConversationHistory
            conversations={history.conversations}
            selectedConversationId={chat.conversationId}
            isLoading={history.isLoading}
            isDisabled={isChatBusy}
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
        {indexing.isMatchingJobActive && (
          <IndexingJobMask
            progress={indexing.matchingJob?.progress ?? null}
          />
        )}
      </div>
    </main>
  );
}
