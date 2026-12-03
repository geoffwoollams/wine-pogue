// Makes a script written for current browsers into ES5 for Wine's jscript, as uwpweb does with web pages' scripts.
// Used at build time for the web polyfills: qjs --std scripts/js-to-es5.js babel.min.js IN.js > OUT.js
import * as std from 'qjs:std';
globalThis.self = globalThis;
globalThis.window = globalThis;
(0, eval)(std.loadFile(scriptArgs[1]));
const src = std.loadFile(scriptArgs[2]);
std.out.puts(Babel.transform(src, {
  sourceType: 'script', compact: true, comments: false, babelrc: false, configFile: false,
  generatorOpts: { jsescOption: { minimal: false } },
  presets: [['env', { targets: { ie: '11' }, modules: false, loose: true, bugfixes: true }]],
  assumptions: { setPublicClassFields: true },
}).code);
