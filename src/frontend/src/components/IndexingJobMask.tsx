import { Loader, Paper, Stack, Text } from "@mantine/core";

interface IndexingJobMaskProps {
  progress: string | null;
}

export function IndexingJobMask({ progress }: IndexingJobMaskProps) {
  return (
    <div
      className="indexing-job-mask"
      role="status"
      aria-live="polite"
      aria-label="Indexing in progress"
    >
      <Paper className="indexing-job-mask-content" shadow="sm" radius="md">
        <Stack align="center" gap="sm">
          <Loader />
          <Text ta="center">
            {progress?.trim() || "Waiting to start indexing…"}
          </Text>
        </Stack>
      </Paper>
    </div>
  );
}
