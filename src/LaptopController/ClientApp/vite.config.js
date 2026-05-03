import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";
export default defineConfig({
    plugins: [react()],
    build: {
        outDir: "../wwwroot",
        emptyOutDir: true
    },
    server: {
        proxy: {
            "/ui/api": "http://127.0.0.1:6767",
            "/api": "http://127.0.0.1:6767"
        }
    }
});
