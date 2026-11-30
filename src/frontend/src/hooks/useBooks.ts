import { useCallback } from "react";
import { useQuery } from "@tanstack/react-query";
import { useSearchParams } from "react-router-dom";
import {
  listBooks,
  type Book,
} from "../api/booksApi";

const DEFAULT_PAGE_SIZE = 5;
const UNKNOWN_ERROR_MESSAGE = "An unexpected error occurred while loading books.";

export function useBooks(pageSize = DEFAULT_PAGE_SIZE) {
  const [searchParams, setSearchParams] = useSearchParams();
  const requestedPage = searchParams.get("page");
  const parsedPage = requestedPage === null ? 0 : Number(requestedPage);
  const page =
    Number.isSafeInteger(parsedPage) && parsedPage >= 0 ? parsedPage : 0;
  const booksQuery = useQuery({
    queryKey: ["books", page, pageSize],
    queryFn: ({ signal }) => listBooks(page, pageSize, signal),
  });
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

  const books: Book[] = booksQuery.data?.items ?? [];
  const currentPage = booksQuery.data?.currentPage ?? page;
  const totalPageCount = booksQuery.data?.totalPageCount ?? 0;
  const error =
    booksQuery.error === null
      ? null
      : booksQuery.error instanceof Error
        ? booksQuery.error.message
        : UNKNOWN_ERROR_MESSAGE;

  return {
    books,
    currentPage,
    pageSize: booksQuery.data?.pageSize ?? pageSize,
    totalPageCount,
    isLoading: booksQuery.isLoading,
    isEmpty: !booksQuery.isLoading && error === null && books.length === 0,
    error,
    setPage,
  };
}
