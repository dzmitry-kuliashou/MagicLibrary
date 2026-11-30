import { useCallback, useEffect, useRef, useState } from "react";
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

interface BookState {
  bookId: string;
  book: Book | null;
  isLoading: boolean;
  error: string | null;
}

interface UpdateState {
  bookId: string;
  isUpdating: boolean;
  error: string | null;
}

export function useBook(bookId: string) {
  const [bookState, setBookState] = useState<BookState>({
    bookId,
    book: null,
    isLoading: true,
    error: null,
  });
  const [updateState, setUpdateState] = useState<UpdateState>({
    bookId,
    isUpdating: false,
    error: null,
  });
  const currentBookIdRef = useRef(bookId);
  const requestIdRef = useRef(0);
  const loadControllerRef = useRef<AbortController | null>(null);
  const updateControllerRef = useRef<AbortController | null>(null);
  const isUpdatingRef = useRef(false);
  currentBookIdRef.current = bookId;

  useEffect(() => {
    const requestId = ++requestIdRef.current;
    const controller = new AbortController();
    loadControllerRef.current?.abort();
    updateControllerRef.current?.abort();
    updateControllerRef.current = null;
    isUpdatingRef.current = false;
    loadControllerRef.current = controller;
    setBookState({ bookId, book: null, isLoading: true, error: null });
    setUpdateState({ bookId, isUpdating: false, error: null });

    void getBook(bookId, controller.signal)
      .then((book) => {
        if (requestId !== requestIdRef.current || controller.signal.aborted) {
          return;
        }

        if (book.id.toLowerCase() !== bookId.toLowerCase()) {
          throw new Error("The requested book could not be loaded.");
        }

        setBookState({
          bookId,
          book,
          isLoading: false,
          error: null,
        });
      })
      .catch((cause: unknown) => {
        if (requestId === requestIdRef.current && !controller.signal.aborted) {
          setBookState({
            bookId,
            book: null,
            isLoading: false,
            error:
              cause instanceof Error
                ? cause.message
                : UNKNOWN_LOAD_ERROR_MESSAGE,
          });
        }
      })
      .finally(() => {
        if (requestId === requestIdRef.current) {
          loadControllerRef.current = null;
        }
      });

    return () => {
      requestIdRef.current += 1;
      controller.abort();
      if (loadControllerRef.current === controller) {
        loadControllerRef.current = null;
      }

      updateControllerRef.current?.abort();
      updateControllerRef.current = null;
      isUpdatingRef.current = false;
    };
  }, [bookId]);

  const updateMetadata = useCallback(
    async (metadata: UpdateBookMetadataRequest): Promise<Book | null> => {
      if (
        bookState.bookId !== bookId ||
        bookState.book === null ||
        currentBookIdRef.current !== bookId ||
        isUpdatingRef.current
      ) {
        return null;
      }

      const controller = new AbortController();
      updateControllerRef.current = controller;
      isUpdatingRef.current = true;
      setUpdateState({ bookId, isUpdating: true, error: null });

      try {
        const updatedBook = await updateBookMetadata(
          bookId,
          metadata,
          controller.signal,
        );
        if (controller.signal.aborted || currentBookIdRef.current !== bookId) {
          return null;
        }

        if (updatedBook.id.toLowerCase() !== bookId.toLowerCase()) {
          throw new Error("The updated book did not match the requested book.");
        }

        setBookState((current) =>
          current.bookId === bookId ? { ...current, book: updatedBook } : current,
        );
        return updatedBook;
      } catch (cause: unknown) {
        if (!controller.signal.aborted && currentBookIdRef.current === bookId) {
          setUpdateState({
            bookId,
            isUpdating: true,
            error:
              cause instanceof Error
                ? cause.message
                : UNKNOWN_UPDATE_ERROR_MESSAGE,
          });
        }

        return null;
      } finally {
        if (updateControllerRef.current === controller) {
          updateControllerRef.current = null;
          isUpdatingRef.current = false;
          if (currentBookIdRef.current === bookId) {
            setUpdateState((current) =>
              current.bookId === bookId
                ? { ...current, isUpdating: false }
                : current,
            );
          }
        }
      }
    },
    [bookId, bookState],
  );

  return {
    book: bookState.bookId === bookId ? bookState.book : null,
    isLoading: bookState.bookId !== bookId || bookState.isLoading,
    error: bookState.bookId === bookId ? bookState.error : null,
    isUpdating:
      updateState.bookId === bookId && updateState.isUpdating,
    updateError: updateState.bookId === bookId ? updateState.error : null,
    updateMetadata,
  };
}
