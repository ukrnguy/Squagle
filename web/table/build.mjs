// Puts the page together in dist/. The relay's address comes from the app's own TableConfig.cs, so there is one place to
// change it; TABLE_URL and TABLE_KEY replace it for tests.
import { cpSync, mkdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { fileURLToPath } from "node:url";

const here = p => fileURLToPath(new URL(p, import.meta.url));
const read = p => readFileSync(here(p), "utf8");
const constant = (file, name) => new RegExp(`const string ${name} = "([^"]*)"`).exec(read(file))?.[1] ?? "";
const core = "../../src/Squagle.Core/", fonts = "../../src/Squagle/Assets/Fonts/";

const url = process.env.TABLE_URL ?? constant(core + "Table/TableConfig.cs", "ProjectUrl");
const key = process.env.TABLE_KEY ?? constant(core + "Table/TableConfig.cs", "PublicKey");
const support = constant(core + "Diagnostics/ProblemReport.cs", "SupportAddress");
if (!support) throw new Error("No address for reports");

rmSync(here("dist"), { recursive: true, force: true });
mkdirSync(here("dist"));
writeFileSync(here("dist/index.html"), read("index.html").replace("CONNECT", url.replace(/\/+$/, "").replace(/^http/, "ws")));
writeFileSync(here("dist/config.json"), JSON.stringify({ url, key, support }));
cpSync(here("js"), here("dist/js"), { recursive: true });
cpSync(here("style.css"), here("dist/style.css"));
cpSync(here("icon.svg"), here("dist/icon.svg"));
cpSync(here(fonts + "osifont-lgpl3fe.ttf"), here("dist/osifont.ttf"));
cpSync(here(fonts + "osifont-LICENSE.txt"), here("dist/osifont-LICENSE.txt"));
console.log(url ? "Built for " + url : "Built without a relay address: the page says tables aren't open yet");
