import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useCallback, useEffect, useRef, useState } from "react";
import {
  getIndexingJob,
  getRunningIndexingJob,
  startIndexing,
  type IndexingJob,
} from "../api/indexingJobsApi";

const POLL_INTERVAL_MS = 5_000;
const RUNNING_JOB_QUERY_KEY = ["indexing-jobs", "running"] as const;
const UNKNOWN_ERROR_MESSAGE = "An unexpected indexing error occurred.";

interface StartedJob {
  bookId: string | null;
  id: string;
}

function isActive(job: IndexingJob | null): job is IndexingJob {
  return job !== null && (job.status === "Pending" || job.status === "Running");
}

function isTerminal(job: IndexingJob | null): job is IndexingJob {
  return job !== null && (job.status === "Completed" || job.status === "Failed");
}

function getErrorMessage(error: unknown): string {
  return error instanceof Error ? error.message : UNKNOWN_ERROR_MESSAGE;
}

export function useIndexingJob(bookId: string | null) {
  const queryClient = useQueryClient();
  const [trackedJob, setTrackedJob] = useState<StartedJob | null>(null);
  const lastHandledTerminalJobId = useRef<string | null>(null);

  const runningJobQuery = useQuery({
    queryKey: RUNNING_JOB_QUERY_KEY,
    queryFn: ({ signal }) => getRunningIndexingJob(signal),
    refetchOnMount: "always",
    refetchOnWindowFocus: false,
    refetchOnReconnect: false,
    retry: false,
  });
  const globalRunningJob = runningJobQuery.data ?? null;
  const recoveredMatchingJob =
    isActive(globalRunningJob) && globalRunningJob.bookId === bookId
      ? globalRunningJob
      : null;
  const trackedMatchingJob =
    trackedJob?.bookId === bookId ? trackedJob : null;
  const matchingJobId =
    trackedMatchingJob?.id ?? recoveredMatchingJob?.id ?? null;
  const polledJobId =
    trackedMatchingJob?.id ??
    (isActive(globalRunningJob) ? globalRunningJob.id : null);
  const matchingJobQuery = useQuery({
    queryKey: ["indexing-jobs", polledJobId],
    queryFn: ({ signal }) => {
      if (polledJobId === null) {
        throw new Error("An indexing job ID is required.");
      }

      return getIndexingJob(polledJobId, signal);
    },
    enabled: polledJobId !== null,
    refetchInterval: (query) =>
      isTerminal(query.state.data ?? null) ? false : POLL_INTERVAL_MS,
    refetchIntervalInBackground: true,
    retry: false,
  });
  const polledJob =
    matchingJobQuery.data ??
    (polledJobId === globalRunningJob?.id ? globalRunningJob : null);
  const matchingJob =
    polledJobId === matchingJobId
      ? polledJob ?? recoveredMatchingJob
      : null;
  const isMatchingJobActive =
    matchingJobId !== null && !isTerminal(matchingJob);
  const isOtherScopeJobRunning =
    isActive(globalRunningJob) && globalRunningJob.bookId !== bookId;

  const startMutation = useMutation({
    mutationFn: (requestedBookId: string | null) =>
      startIndexing(requestedBookId),
    onSuccess: ({ indexingJobId }, requestedBookId) => {
      setTrackedJob({ bookId: requestedBookId, id: indexingJobId });
    },
  });

  useEffect(() => {
    if (
      recoveredMatchingJob !== null &&
      trackedJob?.bookId === bookId &&
      trackedJob.id === recoveredMatchingJob.id
    ) {
      return;
    }

    if (recoveredMatchingJob !== null) {
      setTrackedJob({
        bookId,
        id: recoveredMatchingJob.id,
      });
    }
  }, [bookId, recoveredMatchingJob, trackedJob]);

  useEffect(() => {
    if (!isTerminal(polledJob) || lastHandledTerminalJobId.current === polledJob.id) {
      return;
    }

    lastHandledTerminalJobId.current = polledJob.id;
    queryClient.setQueryData<IndexingJob | null>(
      RUNNING_JOB_QUERY_KEY,
      (runningJob) =>
        runningJob?.id === polledJob.id ? null : runningJob ?? null,
    );
    if (bookId === null) {
      void queryClient.invalidateQueries({ queryKey: ["books"] });
    }
  }, [bookId, polledJob, queryClient]);

  const start = useCallback(() => {
    startMutation.mutate(bookId);
  }, [bookId, startMutation]);
  const retryRunningJobCheck = useCallback(() => {
    void runningJobQuery.refetch();
  }, [runningJobQuery]);

  return {
    globalRunningJob,
    matchingJob,
    isMatchingJobActive,
    isOtherScopeJobRunning,
    isCheckingRunningJob: runningJobQuery.isPending,
    isStartPending: startMutation.isPending,
    isStartDisabled:
      runningJobQuery.isPending ||
      runningJobQuery.isError ||
      startMutation.isPending ||
      isActive(globalRunningJob) ||
      isMatchingJobActive,
    start,
    startError:
      startMutation.error === null
        ? null
        : getErrorMessage(startMutation.error),
    runningJobError:
      runningJobQuery.error === null
        ? null
        : getErrorMessage(runningJobQuery.error),
    retryRunningJobCheck,
  };
}
