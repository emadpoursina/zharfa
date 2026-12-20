/**
 * Dev-only guard for the shared trend chart's titles (spec 010, Phase 18 T092, tester finding
 * flow8-sales-trend-label): the sales trend must be titled/summarised as sales and the Release 1
 * purchasing defaults must stay byte-identical. The frontend has no test framework; this guard
 * runs on plain Node's built-in runner with zero extra dependencies (Node >= 22.12 needs
 * --experimental-strip-types to import the .ts module, which the npm script passes; newer Node
 * strips types by default):
 *
 *   npm --prefix frontend run test:trend
 *
 * The figure text lives in the framework-free module src/components/trendChartText.ts so it can
 * be asserted directly, and the wiring of the two call sites is asserted on the component source
 * (rendering the TSX would need a framework; the structural checks are the committed guard the
 * tester's finding asked for).
 */
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import path from 'node:path';

import {
  PURCHASING_TREND_TITLE,
  SALES_TREND_TITLE,
  purchasingTrendSummary,
  salesTrendSummary,
} from '../src/components/trendChartText.ts';

const here = path.dirname(fileURLToPath(import.meta.url));
const read = (relative) => readFile(path.join(here, relative), 'utf8');

test('the Release 1 purchasing trend title and summary stay unchanged', () => {
  assert.equal(PURCHASING_TREND_TITLE, 'روند خرید خالص ۱۲ ماهه');
  // ASCII month count in the non-empty case, exactly as Release 1 shipped it.
  assert.equal(purchasingTrendSummary(12), 'روند خرید خالص برای 12 ماه');
  assert.equal(purchasingTrendSummary(0), 'روند خرید خالص برای ۱۲ ماه');
});

test('the sales trend title and summary name sales, never purchases', () => {
  assert.equal(SALES_TREND_TITLE, 'روند فروش خالص ۱۲ ماهه');
  assert.ok(SALES_TREND_TITLE.includes('فروش'), 'the sales title must name sales');
  assert.ok(!SALES_TREND_TITLE.includes('خرید'), 'the sales title must not name purchases');
  assert.equal(salesTrendSummary(12), 'روند فروش خالص برای 12 ماه');
  assert.equal(salesTrendSummary(0), 'روند فروش خالص برای ۱۲ ماه');
  assert.ok(!salesTrendSummary(12).includes('خرید'), 'the sales summary must not name purchases');
});

test('TrendChart defaults to the purchasing text and renders the overrides', async () => {
  const source = await read('../src/components/TrendChart.tsx');
  // The purchasing title/summary are the prop defaults, so the Release 1 call renders unchanged.
  assert.match(source, /title = PURCHASING_TREND_TITLE/);
  assert.match(source, /ariaLabel \?\? purchasingTrendSummary\(points\.length\)/);
  // The heading and the SVG summary actually render the (overridable) text.
  assert.match(source, /<h3[^>]*>\{title\}<\/h3>/);
  assert.match(source, /aria-label=\{summary\}/);
  assert.ok(
    !source.includes('روند خرید خالص ۱۲ ماهه</h3>'),
    'the heading must come from the props, not a hardcoded purchasing title',
  );
});

test('the Overview sales section passes the sales title; the purchasing call keeps the default', async () => {
  const source = await read('../src/pages/OverviewPurchasing.tsx');
  const salesCall = source.match(/<TrendChart\s+points=\{sales\.trend\}[\s\S]*?\/>/);
  assert.ok(salesCall, 'the sales section must render the shared trend chart');
  assert.match(salesCall[0], /title=\{SALES_TREND_TITLE\}/, 'the sales trend must carry the sales title');
  assert.match(salesCall[0], /salesTrendSummary\(/, 'the sales trend must carry the sales summary');
  // The Release 1 purchasing call passes no override, so it keeps the purchasing default.
  const purchasingCall = source.match(/<TrendChart\s+points=\{overview\.trend\}[^>]*>/);
  assert.ok(purchasingCall, 'the purchasing section must render the shared trend chart');
  assert.ok(
    !purchasingCall[0].includes('title='),
    'the purchasing trend must keep the default purchasing title',
  );
});
