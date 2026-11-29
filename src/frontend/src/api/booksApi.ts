export interface Book {
  id: string;
  title: string;
  author: string;
  indexingStatus: string;
}

export interface PaginatedBooksResponse {
  items: Book[];
  totalPageCount: number;
  currentPage: number;
  pageSize: number;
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
