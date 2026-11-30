import { loadEnv, defineConfig } from "vite";
import react from "@vitejs/plugin-react";

export default defineConfig(({ mode }) => {
  const { VITE_API_BASE_URL } = loadEnv(mode, process.cwd(), "");
  const apiBaseUrl = VITE_API_BASE_URL || "http://localhost:5100";

  return {
    plugins: [react()],
    server: {
      proxy: {
        "/books": {
          target: apiBaseUrl,
          changeOrigin: true,
        },
        "/librarychat": {
          target: apiBaseUrl,
          changeOrigin: true,
        },
        "/conversations": {
          target: apiBaseUrl,
          changeOrigin: true,
        },
        "/indexing-jobs": {
          target: apiBaseUrl,
          changeOrigin: true,
        },
      },
    },
  };
});
