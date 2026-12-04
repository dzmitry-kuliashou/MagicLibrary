import {
  Alert,
  Anchor,
  Button,
  Group,
  Loader,
  Pagination,
  Table,
  Text,
} from "@mantine/core";
import { Link, useNavigate } from "react-router-dom";
import type { Book } from "../api/booksApi";
import type { IndexingJob } from "../api/indexingJobsApi";

interface BooksTableProps {
  books: Book[];
  currentPage: number;
  totalPageCount: number;
  isLoading: boolean;
  isEmpty: boolean;
  error: string | null;
  onPageChange: (page: number) => void;
  isNavigationDisabled: boolean;
  isIndexingDisabled: boolean;
  isIndexingPending: boolean;
  onStartIndexing: () => void;
  otherScopeJob: IndexingJob | null;
  runningJobError: string | null;
  onRetryRunningJobCheck: () => void;
}

export function BooksTable({
  books,
  currentPage,
  totalPageCount,
  isLoading,
  isEmpty,
  error,
  onPageChange,
  isNavigationDisabled,
  isIndexingDisabled,
  isIndexingPending,
  onStartIndexing,
  otherScopeJob,
  runningJobError,
  onRetryRunningJobCheck,
}: BooksTableProps) {
  const navigate = useNavigate();

  return (
    <section className="books-panel" aria-labelledby="books-list-heading" aria-busy={isLoading}>
      <Group justify="space-between" align="center" mb="md">
        <h2 id="books-list-heading">Books</h2>
        <Button
          onClick={onStartIndexing}
          disabled={isIndexingDisabled}
          loading={isIndexingPending}
        >
          Index new books
        </Button>
      </Group>
      {otherScopeJob !== null && (
        <Alert
          className="indexing-scope-notice"
          color="blue"
          title="Book reindex in progress"
          role="status"
          mb="md"
        >
          Indexing is running for a book. You can continue browsing, but another
          job cannot be started until it finishes.
        </Alert>
      )}
      {runningJobError !== null && (
        <Alert color="red" title="Unable to check indexing status" role="alert" mb="md">
          <Group justify="space-between" align="center">
            <Text>{runningJobError}</Text>
            <Button
              size="xs"
              variant="subtle"
              onClick={onRetryRunningJobCheck}
            >
              Retry
            </Button>
          </Group>
        </Alert>
      )}
      {isLoading ? (
        <Group justify="center" py="xl" role="status">
          <Loader size="sm" />
          <Text>Loading books...</Text>
        </Group>
      ) : error !== null ? (
        <Alert color="red" title="Unable to load books" role="alert">
          {error}
        </Alert>
      ) : isEmpty ? (
        <Text c="dimmed">No books found.</Text>
      ) : (
        <>
          <Table.ScrollContainer className="books-table-scroll" minWidth={560}>
            <Table striped highlightOnHover>
              <Table.Thead>
                <Table.Tr>
                  <Table.Th>File name</Table.Th>
                  <Table.Th>Title</Table.Th>
                  <Table.Th>Author</Table.Th>
                  <Table.Th>Indexing status</Table.Th>
                </Table.Tr>
              </Table.Thead>
              <Table.Tbody>
                {books.map((book) => {
                  const bookPath = `/books/${encodeURIComponent(book.id)}${
                    currentPage > 0 ? `?page=${currentPage}` : ""
                  }`;

                  return (
                    <Table.Tr
                      key={book.id}
                      onClick={
                        isNavigationDisabled
                          ? undefined
                          : () => navigate(bookPath)
                      }
                    >
                      <Table.Td>
                        {isNavigationDisabled ? (
                          book.fileName
                        ) : (
                          <Anchor
                            component={Link}
                            to={bookPath}
                            onClick={(event) => event.stopPropagation()}
                          >
                            {book.fileName}
                          </Anchor>
                        )}
                      </Table.Td>
                      <Table.Td>{book.title}</Table.Td>
                      <Table.Td>{book.author}</Table.Td>
                      <Table.Td>{book.indexingStatus}</Table.Td>
                    </Table.Tr>
                  );
                })}
              </Table.Tbody>
            </Table>
          </Table.ScrollContainer>
          <Group justify="space-between" mt="md">
            <Text size="sm" c="dimmed">
              Page {currentPage + 1} of {totalPageCount} · {books.length} books on this page
            </Text>
            {totalPageCount > 1 && (
              <Pagination
                aria-label="Books pagination"
                value={currentPage + 1}
                total={totalPageCount}
                disabled={isLoading}
                onChange={(pageNumber) => onPageChange(pageNumber - 1)}
              />
            )}
          </Group>
        </>
      )}
    </section>
  );
}
