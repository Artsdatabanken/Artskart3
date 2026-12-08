// @vitest-environment node
// esbuild refuses to load under jsdom, whose TextEncoder returns a Uint8Array from another realm.
import { transformSync } from 'esbuild';
import * as fs from 'node:fs';
import * as path from 'node:path';
import * as process from 'node:process';
import { describe, expect, it } from 'vitest';

// The build parses styles with esbuild as well, but only warns on syntax errors.

const ROOT = process.cwd();
const SRC = path.join(ROOT, 'src');

describe('CSS syntax', () => {
  it('parses every CSS file under src without esbuild warnings', () => {
    const files = fs.readdirSync(SRC, { recursive: true, encoding: 'utf8' }).filter((file) => file.endsWith('.css'));
    expect(files).not.toEqual([]);

    const offenders: string[] = [];
    for (const file of files) {
      const sourcefile = path.relative(ROOT, path.join(SRC, file));
      const css = fs.readFileSync(path.join(SRC, file), 'utf8');
      for (const { text, location } of transformSync(css, { loader: 'css', sourcefile }).warnings) {
        offenders.push(location ? `${sourcefile}:${location.line}:${location.column + 1}  ${text}` : `${sourcefile}  ${text}`);
      }
    }

    expect(offenders, `CSS that esbuild cannot parse cleanly:\n${offenders.join('\n')}`).toEqual([]);
  });
});
