import tailwindcss from "@tailwindcss/vite";
import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";

// https://vite.dev/config/
export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    proxy: {
      "/api/invoices": {
        target:
          process.env["services__payments-api__https__0"] ||
          process.env["services__payments-api__http__0"] ||
          process.env.VITE_PAYMENTS_API_TARGET ||
          "https://localhost:7287",
        changeOrigin: true,
        secure: false,
      },
      "/hubs": {
        target: process.env.VITE_REALTIME_API_TARGET ?? "https://localhost:7277",
        changeOrigin: true,
        secure: false,
        ws: true,
      },
      "/api": {
        target:
          process.env["services__main-api__https__0"] ||
          process.env["services__main-api__http__0"] ||
          process.env.VITE_API_TARGET ||
          "https://localhost:7275",
        changeOrigin: true,
        secure: false,
      },
    },
  },
});
