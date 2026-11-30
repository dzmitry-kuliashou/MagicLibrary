export interface RunIndexingRequest {
  bookId: string | null;
}

export interface RunIndexingResponse {
  indexingJobId: string;
}

export interface IndexingJobFileError {
  fileName: string;
  message: string;
}

export interface IndexingJob {
  id: string;
  bookId: string | null;
  status: "Pending" | "Running" | "Completed" | "Failed";
  progress: string;
  startedAt: string | null;
  completedAt: string | null;
  failureMessage: string | null;
  fileErrors: IndexingJobFileError[];
}

export async function startIndexing(
  bookId: string | null,
  signal?: AbortSignal,
): Promise<RunIndexingResponse> {
  const response = await fetch("/indexing-jobs", {
    method: "POST",
    headers: {
      "Content-Type": "application/json",
    },
    body: JSON.stringify({ bookId } satisfies RunIndexingRequest),
    signal,
  });
  if (!response.ok) {
    throw new Error(`Failed to start indexing (${response.status}).`);
  }

  return (await response.json()) as RunIndexingResponse;
}

export async function getIndexingJob(
  indexingJobId: string,
  signal?: AbortSignal,
): Promise<IndexingJob> {
  const response = await fetch(
    `/indexing-jobs/${encodeURIComponent(indexingJobId)}`,
    { signal },
  );
  if (!response.ok) {
    throw new Error(`Failed to load indexing job (${response.status}).`);
  }

  return (await response.json()) as IndexingJob;
}

export async function getRunningIndexingJob(
  signal?: AbortSignal,
): Promise<IndexingJob | null> {
  const response = await fetch("/indexing-jobs/running", { signal });
  if (response.status === 404) {
    return null;
  }
  if (!response.ok) {
    throw new Error(`Failed to load running indexing job (${response.status}).`);
  }

  return (await response.json()) as IndexingJob;
}
