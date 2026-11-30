import { useCallback, useEffect, useState } from "react";
import { useSearchParams } from "react-router-dom";
import {
  listBooks,
  type Book,
  type PaginatedBooksResponse,
} from "../api/booksApi";

const DEFAULT_PAGE_SIZE = 10;
const UNKNOWN_ERROR_MESSAGE = "An unexpected error occurred while loading books.";

export function useBooks(pageSize = DEFAULT_PAGE_SIZE) {
  const [searchParams, setSearchParams] = useSearchParams();
  const requestedPage = searchParams.get("page");
  const parsedPage = requestedPage === null ? 0 : Number(requestedPage);
  const page =
    Number.isSafeInteger(parsedPage) && parsedPage >= 0 ? parsedPage : 0;
  const [response, setResponse] = useState<PaginatedBooksResponse | null>(null);
  const [isLoading, setIsLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const setPage = useCallback(
    (nextPage: number) => {
      setSearchParams((currentParams) => {
        const nextParams = new URLSearchParams(currentParams);
        if (nextPage === 0) {
          nextParams.delete("page");
        } else {
          nextParams.set("page", String(nextPage));
        }

        return nextParams;
      });
    },
    [setSearchParams],
  );

  useEffect(() => {
    const controller = new AbortController();
    let isCurrentRequest = true;

    setIsLoading(true);
    setError(null);
    setResponse(null);

    void listBooks(page, pageSize, controller.signal)
      .then((result) => {
        if (isCurrentRequest) {
          setResponse(result);
        }
      })
      .catch((cause: unknown) => {
        if (isCurrentRequest && !controller.signal.aborted) {
          setError(
            cause instanceof Error
              ? cause.message
              : UNKNOWN_ERROR_MESSAGE,
          );
        }
      })
      .finally(() => {
        if (isCurrentRequest) {
          setIsLoading(false);
        }
      });

    return () => {
      isCurrentRequest = false;
      controller.abort();
    };
  }, [page, pageSize]);

  const books: Book[] = response?.items ?? [];
  const currentPage = response?.currentPage ?? page;
  const totalPageCount = response?.totalPageCount ?? 0;

  return {
    books,
    currentPage,
    pageSize: response?.pageSize ?? pageSize,
    totalPageCount,
    isLoading,
    isEmpty: !isLoading && error === null && books.length === 0,
    error,
    setPage,
  };
}
