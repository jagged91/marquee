import preact from "@preact/preset-vite";
import { defineConfig } from "vite";
export default defineConfig({ plugins: [preact()], base: "./", build: { rolldownOptions: { output: { assetFileNames: "assets/[hash][extname]" } }, target: "chrome120", outDir: "dist", assetsInlineLimit: 0 } });
