import { useCallback, useEffect, useRef } from "react";
import {
  useMutation,
  useQuery,
  useQueryClient,
} from "@tanstack/react-query";
import {
  getBook,
  updateBookMetadata,
  type Book,
  type UpdateBookMetadataRequest,
} from "../api/booksApi";

const UNKNOWN_LOAD_ERROR_MESSAGE =
  "An unexpected error occurred while loading the book.";
const UNKNOWN_UPDATE_ERROR_MESSAGE =
  "An unexpected error occurred while updating the book.";

interface UpdateBookVariables {
  bookId: string;
  metadata: UpdateBookMetadataRequest;
  signal: AbortSignal;
}

export function useBook(bookId: string) {
  const queryClient = useQueryClient();
  const bookQuery = useQuery({
    queryKey: ["book", bookId],
    queryFn: async ({ signal }) => {
      const book = await getBook(bookId, signal);
      if (book.id.toLowerCase() !== bookId.toLowerCase()) {
        throw new Error("The requested book could not be loaded.");
      }

      return book;
    },
  });
  const updateMutation = useMutation<Book, Error, UpdateBookVariables>({
    mutationFn: async ({ bookId: requestedBookId, metadata, signal }) => {
      const updatedBook = await updateBookMetadata(
        requestedBookId,
        metadata,
        signal,
      );
      if (updatedBook.id.toLowerCase() !== requestedBookId.toLowerCase()) {
        throw new Error("The updated book did not match the requested book.");
      }

      return updatedBook;
    },
    onSuccess: async (updatedBook, variables) => {
      if (variables.signal.aborted) {
        return;
      }

      queryClient.setQueryData<Book>(["book", variables.bookId], updatedBook);
      await queryClient.invalidateQueries({ queryKey: ["books"] });
    },
  });
  const currentBookIdRef = useRef(bookId);
  const updateControllerRef = useRef<AbortController | null>(null);
  const isUpdatingRef = useRef(false);
  currentBookIdRef.current = bookId;

  useEffect(() => {
    updateControllerRef.current?.abort();
    updateControllerRef.current = null;
    isUpdatingRef.current = false;

    return () => {
      updateControllerRef.current?.abort();
      updateControllerRef.current = null;
      isUpdatingRef.current = false;
    };
  }, [bookId]);

  const updateMetadata = useCallback(
    async (metadata: UpdateBookMetadataRequest): Promise<Book | null> => {
      if (
        bookQuery.data === undefined ||
        currentBookIdRef.current !== bookId ||
        isUpdatingRef.current
      ) {
        return null;
      }

      const controller = new AbortController();
      updateControllerRef.current = controller;
      isUpdatingRef.current = true;

      try {
        return await updateMutation.mutateAsync({
          bookId,
          metadata,
          signal: controller.signal,
        });
      } catch (cause: unknown) {
        if (!(cause instanceof Error)) {
          throw cause;
        }

        return null;
      } finally {
        if (updateControllerRef.current === controller) {
          updateControllerRef.current = null;
          isUpdatingRef.current = false;
        }
      }
    },
    [bookId, bookQuery.data, updateMutation.mutateAsync],
  );

  const error =
    bookQuery.error === null
      ? null
      : bookQuery.error instanceof Error
        ? bookQuery.error.message
        : UNKNOWN_LOAD_ERROR_MESSAGE;
  const updateError =
    updateMutation.variables?.bookId !== bookId || updateMutation.error === null
      ? null
      : updateMutation.error instanceof Error
        ? updateMutation.error.message
        : UNKNOWN_UPDATE_ERROR_MESSAGE;

  return {
    book: bookQuery.data ?? null,
    isLoading: bookQuery.isLoading,
    error,
    isUpdating:
      updateMutation.isPending && updateMutation.variables?.bookId === bookId,
    updateError,
    updateMetadata,
  };
}
