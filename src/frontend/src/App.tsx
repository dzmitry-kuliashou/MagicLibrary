import { createBrowserRouter, RouterProvider } from "react-router-dom";
import { BookDetailsPage } from "./pages/BookDetailsPage";
import { BooksPage } from "./pages/BooksPage";

const router = createBrowserRouter([
  { path: "/", element: <BooksPage /> },
  { path: "/books/:bookId", element: <BookDetailsPage /> },
]);

function App() {
  return <RouterProvider router={router} />;
}

export default App;
