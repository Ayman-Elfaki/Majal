// Writes llms.txt and llms-full.txt from docs/content, at the root and for the docs site.
import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..')
const content = path.join(root, 'docs/content')
const site = 'https://ayman-elfaki.github.io/Majal'
const repository = 'https://github.com/Ayman-Elfaki/Majal/blob/main'
const summary = 'An opinionated library for the domain and application layer of .NET 11: aggregates with one type per state, features in one file, modules and workflows, from attributes and source generators.'

const read = file => fs.readFileSync(file, 'utf8').replaceAll('\r\n', '\n')
const byNumber = (a, b) => Number.parseInt(a) - Number.parseInt(b)
const slug = name => name.replace(/^\d+\./, '').replace(/\.md$/, '')
const field = (text, name) => {
  const value = text.match(new RegExp(`^${name}: (.+)$`, 'm'))?.[1]
  if (!value) throw new Error(`There is no ${name} in:\n${text.slice(0, 200)}`)
  return value
}

const sections = fs.readdirSync(content).filter(name => /^\d+\./.test(name)).sort(byNumber).map(folder => ({
  title: field(read(path.join(content, folder, '.navigation.yml')), 'title'),
  pages: fs.readdirSync(path.join(content, folder)).filter(name => name.endsWith('.md')).sort(byNumber).map((name) => {
    const [, matter, body] = read(path.join(content, folder, name)).match(/^---\n([\s\S]*?)\n---\n([\s\S]*)$/)
    return {
      title: field(matter, 'title'),
      description: field(matter, 'description'),
      body: body.trim(),
      file: `docs/content/${folder}/${name}`,
      route: ['', slug(folder), slug(name)].filter(part => part !== 'index').join('/')
    }
  })
}))

const index = [
  '# Majal', '', `> ${summary}`, '',
  ...sections.flatMap(section => [`## ${section.title}`, '', ...section.pages.map(page => `- [${page.title}](${site}${page.route}): ${page.description}`), '']),
  '## Optional', '', `- [Everything in one file](${site}/llms-full.txt)`, ''
].join('\n')

// Links between pages lead to the site, since a reader of the one file may see only a part of it.
const full = [
  '# Majal', '', `> ${summary}`, '',
  ...sections.flatMap(section => section.pages.flatMap(page => [
    `# ${section.title}: ${page.title}`, '', `Source: ${repository}/${page.file}`, '', page.body.replace(/\]\((\/[^)]*)\)/g, `](${site}$1)`), '', '---', ''
  ]))
].join('\n')

for (const folder of [root, path.join(root, 'docs/public')]) {
  fs.writeFileSync(path.join(folder, 'llms.txt'), index)
  fs.writeFileSync(path.join(folder, 'llms-full.txt'), full)
}

console.log(`${sections.reduce((count, section) => count + section.pages.length, 0)} pages`)
