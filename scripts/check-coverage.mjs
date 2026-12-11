import { readFile, readdir, stat } from 'node:fs/promises';
import { join } from 'node:path';

const root = 'TestResults';
const paths = (await readdir(root, { recursive: true }))
  .filter((entry) => entry.endsWith('coverage.cobertura.xml'))
  .map((entry) => join(root, entry));
const candidates = await Promise.all(paths.map(async (path) => ({ path, time: (await stat(path)).mtimeMs })));
candidates.sort((first, second) => second.time - first.time);
if (!candidates[0]) throw new Error('Run the SQL Server test suite before checking coverage.');
const xml = await readFile(candidates[0].path, 'utf8');
const header = xml.match(/<coverage\b[^>]*\bline-rate="([0-9.]+)"/);
const rate = header ? Number(header[1]) : NaN;
if (!Number.isFinite(rate)) throw new Error('Coverage report did not include a line rate.');
console.log('Domain and SQL data code line coverage: ' + (rate * 100).toFixed(2) + '%');
if (rate < 0.65) process.exitCode = 1;
