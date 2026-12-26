import { build } from "esbuild";
import { copyFile, mkdir, rm } from "node:fs/promises";
import path from "node:path";

const root = import.meta.dirname;
const output = path.join(root, "dist");

await rm(output, { recursive: true, force: true });
await mkdir(path.join(output, "styles"), { recursive: true });

await build({
  entryPoints: {
    app: path.join(root, "src", "main.js"),
    highlight: path.join(root, "src", "export-highlight.js")
  },
  bundle: true,
  minify: true,
  sourcemap: false,
  target: ["chrome110"],
  outdir: output,
  entryNames: "[name]",
  legalComments: "eof"
});

await Promise.all([
  copyFile(path.join(root, "index.html"), path.join(output, "index.html")),
  copyFile(path.join(root, "src", "styles.css"), path.join(output, "styles", "app.css")),
  copyFile(
    path.join(root, "node_modules", "github-markdown-css", "github-markdown.css"),
    path.join(output, "styles", "github-markdown.css")
  ),
  copyFile(
    path.join(root, "node_modules", "github-markdown-css", "github-markdown-dark.css"),
    path.join(output, "styles", "github-markdown-dark.css")
  ),
  copyFile(
    path.join(root, "node_modules", "highlight.js", "styles", "github.css"),
    path.join(output, "styles", "highlight.css")
  ),
  copyFile(
    path.join(root, "node_modules", "highlight.js", "styles", "github-dark.css"),
    path.join(output, "styles", "highlight-dark.css")
  )
]);
