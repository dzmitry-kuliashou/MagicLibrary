export interface Book {
  id: string;
  fileName: string;
  title: string;
  author: string;
  indexingStatus: string;
}

export interface UpdateBookMetadataRequest {
  title: string;
  author: string | null;
}

export interface PaginatedBooksResponse {
  items: Book[];
  totalPageCount: number;
  currentPage: number;
  pageSize: number;
}

export async function getBook(
  bookId: string,
  signal?: AbortSignal,
): Promise<Book> {
  const response = await fetch(`/books/${encodeURIComponent(bookId)}`, { signal });
  if (!response.ok) {
    throw new Error(`Failed to load book (${response.status}).`);
  }

  return (await response.json()) as Book;
}

export async function updateBookMetadata(
  bookId: string,
  metadata: UpdateBookMetadataRequest,
  signal?: AbortSignal,
): Promise<Book> {
  const response = await fetch(`/books/${encodeURIComponent(bookId)}`, {
    method: "PATCH",
    headers: {
      "Content-Type": "application/json",
    },
    body: JSON.stringify({
      title: metadata.title,
      author: metadata.author,
    }),
    signal,
  });
  if (!response.ok) {
    throw new Error(`Failed to update book (${response.status}).`);
  }

  return (await response.json()) as Book;
}

export async function listBooks(
  page: number,
  pageSize: number,
  signal?: AbortSignal,
): Promise<PaginatedBooksResponse> {
  const query = new URLSearchParams({
    p: String(page),
    ps: String(pageSize),
  });
  const response = await fetch(`/books?${query}`, { signal });
  if (!response.ok) {
    throw new Error(`Failed to load books (${response.status}).`);
  }

  return (await response.json()) as PaginatedBooksResponse;
}
