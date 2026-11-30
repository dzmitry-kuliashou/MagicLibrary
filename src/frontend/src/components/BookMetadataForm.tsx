import { Alert, Button, Stack, TextInput } from "@mantine/core";
import { useEffect, useState } from "react";
import type { FormEvent } from "react";
import type {
  Book,
  UpdateBookMetadataRequest,
} from "../api/booksApi";

interface BookMetadataFormProps {
  book: Book;
  isUpdating: boolean;
  updateError: string | null;
  onSave: (metadata: UpdateBookMetadataRequest) => Promise<Book | null>;
  onUnsavedChangesChange: (hasUnsavedChanges: boolean) => void;
}

export function BookMetadataForm({
  book,
  isUpdating,
  updateError,
  onSave,
  onUnsavedChangesChange,
}: BookMetadataFormProps) {
  const [title, setTitle] = useState(book.title);
  const [author, setAuthor] = useState(book.author ?? "");
  const hasUnsavedChanges =
    title !== book.title || author !== (book.author ?? "");

  useEffect(() => {
    setTitle(book.title);
    setAuthor(book.author ?? "");
  }, [book.id, book.title, book.author]);

  useEffect(() => {
    onUnsavedChangesChange(hasUnsavedChanges);
  }, [hasUnsavedChanges, onUnsavedChangesChange]);

  const handleSubmit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (isUpdating || !hasUnsavedChanges || title.trim().length === 0) {
      return;
    }

    await onSave({
      title,
      author: author.trim().length === 0 ? null : author,
    });
  };

  return (
    <section className="book-metadata-panel" aria-labelledby="book-metadata-heading">
      <h2 id="book-metadata-heading">Book metadata</h2>
      <form className="book-metadata-form" onSubmit={handleSubmit}>
        <Stack gap="sm">
          <TextInput label="File name" value={book.fileName} readOnly />
          <TextInput
            label="Title"
            value={title}
            onChange={(event) => setTitle(event.currentTarget.value)}
            required
            disabled={isUpdating}
          />
          <TextInput
            label="Author"
            value={author}
            onChange={(event) => setAuthor(event.currentTarget.value)}
            disabled={isUpdating}
          />
          <TextInput
            label="Indexing status"
            value={book.indexingStatus}
            readOnly
          />
          {updateError !== null && (
            <Alert color="red" title="Unable to update book" role="alert">
              {updateError}
            </Alert>
          )}
          <Button
            type="submit"
            disabled={
              isUpdating ||
              !hasUnsavedChanges ||
              title.trim().length === 0
            }
          >
            {isUpdating ? "Saving..." : "Save changes"}
          </Button>
        </Stack>
      </form>
    </section>
  );
}
