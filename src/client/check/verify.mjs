// Checks that the minified production output behaves like the source.
//
// Bundles the Fable library, the app modules and some cases with webpack.prod.js, then runs the
// same cases against that bundle and against the unbundled files in Node. Any difference fails the
// build. It exists because a minifier once miscompiled List.item (see webpack.prod.js).
//
// Usage: node check/verify.mjs [webpack config]   (after `dotnet fable src`)
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import vm from "node:vm";
import { createRequire } from "node:module";
import { fileURLToPath, pathToFileURL } from "node:url";
import { run } from "./cases.mjs";

const require = createRequire(import.meta.url);
const clientDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const srcDir = path.join(clientDir, "src");
const fableModules = path.join(srcDir, "fable_modules");

const packageDir = prefix => {
    const name = fs.readdirSync(fableModules).find(d => d.startsWith(prefix));
    if (!name) throw new Error(`${prefix}* not found in fable_modules. Run "dotnet fable src" first.`);
    return path.join(fableModules, name);
};

const appModules = dir =>
    fs.readdirSync(path.join(srcDir, dir), { withFileTypes: true }).flatMap(e => {
        const relative = `${dir}/${e.name}`;
        if (e.isDirectory()) return appModules(relative);
        // Only output whose .fs file still exists, so leftovers from deleted files are skipped
        return e.name.endsWith(".fs") && fs.existsSync(path.join(srcDir, `${relative}.js`)) ? [relative] : [];
    });

function modules() {
    const library = packageDir("fable-library-js");
    const thoth = packageDir("Thoth.Json.");
    const result = {};
    for (const name of ["List", "Array", "Seq", "Map", "Set", "String", "Date", "Option", "Util", "Reflection"])
        result[name] = path.join(library, `${name}.js`);
    result.Encode = path.join(thoth, "Encode.fs.js");
    result.Decode = path.join(thoth, "Decode.fs.js");
    for (const file of ["util", "domain", "components", "features"].flatMap(appModules))
        result[file.replace(/\.fs$/, "")] = path.join(srcDir, `${file}.js`);
    result.React = require.resolve("react");
    result.ReactServer = require.resolve("react-dom/server.browser");
    return result;
}

// Functions are imported one by one, leaving out F# class members (`Type__Member`), so the minifier
// can inline those into their callers as it does in the app. Importing a whole module keeps them apart,
// and that hid the List.item bug.
async function bundle(files, exported, configFile, outDir) {
    const entry = path.join(outDir, "entry.js");
    const imports = [];
    const objects = Object.entries(files).map(([name, file], i) => {
        const from = JSON.stringify(file.replaceAll("\\", "/"));
        if (name.startsWith("React")) {
            imports.push(`import * as m${i} from ${from};`);
            return `${JSON.stringify(name)}: m${i}`;
        }
        // util/Save's cases call its queue's methods
        const names = Object.keys(exported[name]).filter(n => name === "util/Save" || !n.includes("__"));
        imports.push(`import { ${names.map(n => `${n} as m${i}_${n}`).join(", ")} } from ${from};`);
        return `${JSON.stringify(name)}: { ${names.map(n => `${n}: m${i}_${n}`).join(", ")} }`;
    });
    fs.writeFileSync(entry, `${imports.join("\n")}\nglobalThis.__check = { ${objects.join(", ")} };\n`);
    const config = require(configFile);
    const webpack = require("webpack");
    await new Promise((resolve, reject) =>
        webpack(
            { ...config, context: clientDir, entry, output: { path: outDir, filename: "bundle.js" }, performance: { hints: false } },
            (error, stats) =>
                error || stats.hasErrors() ? reject(error ?? new Error(stats.toString("errors-only"))) : resolve()
        )
    );
    vm.runInThisContext(fs.readFileSync(path.join(outDir, "bundle.js"), "utf8"));
    return globalThis.__check;
}

async function unbundled(files) {
    const result = {};
    for (const [name, file] of Object.entries(files)) {
        const namespace = await import(pathToFileURL(file).href);
        // CommonJS packages expose their exports on `default` when imported from Node
        result[name] = namespace.default && name.startsWith("React") ? namespace.default : namespace;
    }
    return result;
}

process.env.NODE_ENV = "production";
// The app modules look for their DOM containers when loaded
globalThis.window = globalThis;
globalThis.document = { getElementById: () => null, getElementsByClassName: () => [] };

const outDir = fs.mkdtempSync(path.join(os.tmpdir(), "myteam-check-"));
let failed = true;
try {
    const files = modules();
    const source = await unbundled(files);
    const expected = await run(source);
    const actual = await run(await bundle(files, source, path.resolve(clientDir, process.argv[2] ?? "webpack.prod.js"), outDir));

    const broken = expected.filter(c => c.error);
    const different = expected.filter((c, i) => c.value !== actual[i]?.value);

    for (const c of broken) console.error(`Check case failed on the unbundled source: ${c.name}: ${c.value}`);
    for (const c of different.slice(0, 15)) {
        const got = actual.find(a => a.name === c.name)?.value ?? "(missing)";
        let at = 0;
        while (at < c.value.length && c.value[at] === got[at]) at++;
        const part = s => s.slice(Math.max(0, at - 40), at + 80);
        console.error(`DIFFERS ${c.name}\n  source:   ${part(c.value)}\n  minified: ${part(got)}`);
    }

    failed = broken.length > 0 || different.length > 0 || expected.length !== actual.length;
    console.log(
        failed
            ? `Minified output check FAILED: ${different.length} of ${expected.length} cases differ, ${broken.length} broken.`
            : `Minified output check passed: ${expected.length} cases match.`
    );
} finally {
    fs.rmSync(outDir, { recursive: true, force: true });
    // React's server renderer keeps a MessageChannel open
    process.exit(failed ? 1 : 0);
}
