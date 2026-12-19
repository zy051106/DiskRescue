import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
const read = path => readFileSync(new URL('../' + path, import.meta.url), 'utf8');
const root = 'https://zy051106.github.io/DiskRescue/';
const release = JSON.parse(read('download.json'));
const urls = [root, root + 'zh.html'];
const locations = [...read('website/sitemap.xml').matchAll(/<loc>([^<]+)<\/loc>/g)];
assert.deepEqual(locations.map(m => m[1]), urls);
for (const [i, name] of ['index.html', 'zh.html'].entries()) {
  const html = read('website/' + name);
  assert.match(html, /<meta name="description" content="[^"]+">/);
  assert.doesNotMatch(html, /noindex|nofollow/i);
  assert.equal(html.match(/rel="canonical"/g)?.length, 1);
  assert.ok(html.includes('rel="canonical" href="' + urls[i] + '"'));
  for (const [lang, url] of [['en', root], ['zh-Hans', urls[1]], ['x-default', root]]) {
    assert.ok(html.includes('hreflang="' + lang + '" href="' + url + '"'), lang);
  }
  const app = JSON.parse(html.match(/<script type="application\/ld\+json">([^<]+)<\/script>/)[1]);
  assert.equal(app.url, urls[i]);
  assert.equal('v' + app.softwareVersion, release.tag);
  assert.ok(html.includes('href="' + release.release + '"'));
  assert.ok(html.includes('href="' + (i ? './' : 'zh.html') + '"'));
  console.log('PASS', name, 'canonical, alternates, sitemap and release metadata');
}
