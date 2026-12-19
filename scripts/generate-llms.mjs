import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const repoRootDir = path.resolve(__dirname, '..');

const siteBaseUrl = 'https://ayman-elfaki.github.io/Majal';

// Documents to include in order (single source of truth: docs/content/)
const docSections = [
  {
    category: 'Getting Started',
    items: [
      {
        title: 'Project Overview & Introduction',
        file: 'docs/content/1.getting-started/1.index.md',
        route: '/getting-started',
        anchor: 'introduction',
        description: 'Introduction to Majal, design principles, generated building blocks, and the full-stack EShop sample.'
      },
      {
        title: 'Installation',
        file: 'docs/content/1.getting-started/2.installation.md',
        route: '/getting-started/installation',
        anchor: 'installation',
        description: 'Installation via .NET CLI, PackageReference, or NuGet, first domain model walkthrough, and building from source.'
      },
      {
        title: 'Packages & Compatibility',
        file: 'docs/content/1.getting-started/3.packages.md',
        route: '/getting-started/packages',
        anchor: 'packages-and-compatibility',
        description: 'Package matrix (Majal, EntityFrameworkCore, AspNetCore, DataProtection, Modularity) and .NET 10 / .NET 11 target frameworks.'
      },
      {
        title: 'AI Agents & Coding Skill',
        file: 'docs/content/1.getting-started/4.ai-agents.md',
        route: '/getting-started/ai-agents',
        anchor: 'ai-agents-and-skill',
        description: 'Comprehensive guidelines and common patterns for AI coding assistants implementing DDD with Majal.'
      }
    ]
  },
  {
    category: 'Domain Modeling',
    items: [
      {
        title: 'Entities Guide',
        file: 'docs/content/2.domain-modeling/1.entities.md',
        route: '/domain-modeling/entities',
        anchor: 'entities-guide',
        description: 'Time-ordered UUID v7 ids assigned in code, identity equality, [Encapsulated] collections, and [References<T>].'
      },
      {
        title: 'Aggregates Guide',
        file: 'docs/content/2.domain-modeling/2.aggregates.md',
        route: '/domain-modeling/aggregates',
        anchor: 'aggregates-guide',
        description: 'Aggregate roots, IDomainEvent, Raise, DequeueDomainEvents, IDomainEventReaction, Touch, Version, AssertVersion, and EnsureInvariants.'
      },
      {
        title: 'Value Objects Guide',
        file: 'docs/content/2.domain-modeling/3.value-objects.md',
        route: '/domain-modeling/value-objects',
        anchor: 'value-objects-guide',
        description: 'Generic [ValueObject<T>], enum-based value objects, multi-property [ValueObject], structural equality, and converters.'
      },
      {
        title: 'State Machines Guide',
        file: 'docs/content/2.domain-modeling/4.state-machines.md',
        route: '/domain-modeling/state-machines',
        anchor: 'state-machines-guide',
        description: '[StateMachine] status enums with [TransitionsTo], TransitionTo, TryTransitionTo, CanTransitionTo, NextStates, and IsFinal.'
      },
      {
        title: 'Timelines Guide',
        file: 'docs/content/2.domain-modeling/5.timelines.md',
        route: '/domain-modeling/timelines',
        anchor: 'timelines-guide',
        description: '[Timeline] append-only lifecycle history with Actor tracking stored in a single JSON column.'
      },
      {
        title: 'Errors & Outcome<T> Guide',
        file: 'docs/content/2.domain-modeling/6.errors-and-outcomes.md',
        route: '/domain-modeling/errors-and-outcomes',
        anchor: 'errors-and-outcomes',
        description: 'Guard checks, DomainException hierarchy, error code catalogs, and .NET 11 C# 15 union Outcome<T>.'
      }
    ]
  },
  {
    category: 'Entity Traits',
    items: [
      {
        title: 'Auditables Guide',
        file: 'docs/content/3.entity-traits/1.auditables.md',
        route: '/entity-traits/auditables',
        anchor: 'auditables-guide',
        description: 'CreatedAt and UpdatedAt timestamps stamped once per save from a TimeProvider.'
      },
      {
        title: 'Soft Deletes Guide',
        file: 'docs/content/3.entity-traits/2.soft-deletes.md',
        route: '/entity-traits/soft-deletes',
        anchor: 'soft-deletes-guide',
        description: 'Soft deletion with DeletedAt, Delete/Restore, named query filters, cascade safety, and filtered unique indexes.'
      },
      {
        title: 'Translatables Guide',
        file: 'docs/content/3.entity-traits/3.translatables.md',
        route: '/entity-traits/translatables',
        anchor: 'translatables-guide',
        description: 'Translation rows with [Translatable<TLocale>] and inline LocalizedText / Localized<T> JSON value records.'
      },
      {
        title: 'Scopes Guide',
        file: 'docs/content/3.entity-traits/4.scopes.md',
        route: '/entity-traits/scopes',
        anchor: 'scopes-guide',
        description: 'Multi-tenant, branch, and owner isolation using [ScopeKey], [ScopeRoot], named scope filters, and GetOwnedAsync.'
      },
      {
        title: 'Sortables Guide',
        file: 'docs/content/3.entity-traits/5.sortables.md',
        route: '/entity-traits/sortables',
        anchor: 'sortables-guide',
        description: 'User-defined ordering with SortOrder, MoveTo(int), and batched single-statement ReorderAsync.'
      }
    ]
  },
  {
    category: 'Integrations',
    items: [
      {
        title: 'EF Core Setup & Conventions',
        file: 'docs/content/4.integrations/1.ef-core.md',
        route: '/integrations/ef-core',
        anchor: 'ef-core-setup',
        description: 'MajalDbContext, UseMajal, MajalConventionOptions, model conventions, save pipeline, interceptors, and C# 15 union columns.'
      },
      {
        title: 'EF Core Querying & Caching',
        file: 'docs/content/4.integrations/2.ef-core-querying.md',
        route: '/integrations/ef-core-querying',
        anchor: 'ef-core-querying',
        description: 'Named filters, GetAsync/TryGetAsync, EnsureUniqueAsync, EnsureReferencesExistAsync, LikePattern, [Searchable], ToKeysetPageAsync, and [Cached].'
      },
      {
        title: 'Modularity & Settings',
        file: 'docs/content/4.integrations/3.modularity.md',
        route: '/integrations/modularity',
        anchor: 'modularity-and-settings',
        description: '[Module] declarations, schema binding, boundary diagnostics (MJ022–MJ026), [Settings], and attribute-based DI registration.'
      },
      {
        title: 'ASP.NET Core Integration',
        file: 'docs/content/4.integrations/4.aspnetcore.md',
        route: '/integrations/aspnetcore',
        anchor: 'aspnetcore-integration',
        description: 'MajalExceptionHandler RFC 7807 ProblemDetails, Outcome<T>.ToHttpResult(), and AddReadOnlyRequests().'
      },
      {
        title: 'Data Protection Integration',
        file: 'docs/content/4.integrations/5.data-protection.md',
        route: '/integrations/data-protection',
        anchor: 'data-protection-integration',
        description: 'Transparent column-level encryption for [Protected] string properties with ASP.NET Core Data Protection.'
      }
    ]
  },
  {
    category: 'Tutorials',
    items: [
      {
        title: 'Tutorials Overview',
        file: 'docs/content/5.tutorials/1.index.md',
        route: '/tutorials',
        anchor: 'tutorials-overview',
        description: 'Overview of the 5-part hands-on tutorial series and mapping to samples/EShop.'
      },
      {
        title: 'Tutorial 1: Build Your First Domain',
        file: 'docs/content/5.tutorials/2.build-your-first-domain.md',
        route: '/tutorials/build-your-first-domain',
        anchor: 'tutorial-1-first-domain',
        description: 'Model an Order aggregate with value objects, Guard rules, EnsureInvariants(), and unit tests.'
      },
      {
        title: 'Tutorial 2: EF Core & Minimal APIs',
        file: 'docs/content/5.tutorials/3.ef-core-and-api.md',
        route: '/tutorials/ef-core-and-api',
        anchor: 'tutorial-2-ef-core-api',
        description: 'Connect MajalDbContext, AddMajal, RFC 7807 ProblemDetails, Outcome<T>.ToHttpResult(), and keyset pagination.'
      },
      {
        title: 'Tutorial 3: Order Workflow & Reactions',
        file: 'docs/content/5.tutorials/4.order-workflow-state-machine.md',
        route: '/tutorials/order-workflow-state-machine',
        anchor: 'tutorial-3-order-workflow',
        description: 'Add [StateMachine], [Timeline], in-save IDomainEventReaction, and AfterCommit publishing.'
      },
      {
        title: 'Tutorial 4: Multi-Tenant Localized SaaS',
        file: 'docs/content/5.tutorials/5.multi-tenant-localized-saas.md',
        route: '/tutorials/multi-tenant-localized-saas',
        anchor: 'tutorial-4-multi-tenant-saas',
        description: 'Build a scoped, localized catalog with [ScopeKey], LocalizedText, [SoftDeletable], [Sortable], and [Cached].'
      },
      {
        title: 'Tutorial 5: Modular Monolith Architecture',
        file: 'docs/content/5.tutorials/6.modular-monolith.md',
        route: '/tutorials/modular-monolith',
        anchor: 'tutorial-5-modular-monolith',
        description: 'Architect a modular monolith with [Module], schema isolation, boundary diagnostics, [Settings], and [Protected].'
      }
    ]
  },
  {
    category: 'Reference',
    items: [
      {
        title: 'Attributes & Interfaces',
        file: 'docs/content/6.reference/1.attributes.md',
        route: '/reference/attributes',
        anchor: 'attributes-reference',
        description: 'Complete cheat sheet of all Majal attributes and interfaces.'
      },
      {
        title: 'Compiler Diagnostics (MJ001–MJ030)',
        file: 'docs/content/6.reference/2.diagnostics.md',
        route: '/reference/diagnostics',
        anchor: 'diagnostics-reference',
        description: 'Complete list of Roslyn analyzer and generator diagnostics with severities and .editorconfig examples.'
      },
      {
        title: 'Migration Guide',
        file: 'docs/content/6.reference/3.migration.md',
        route: '/reference/migration',
        anchor: 'migration-guide',
        description: 'Upgrading from earlier Majal alpha APIs to the current conventions and unified AddMajal builder.'
      }
    ]
  }
];

function stripMdcDirectives(text) {
  const lines = text.split(/\r?\n/);
  const out = [];
  let inFence = false;

  for (const line of lines) {
    if (/^```/.test(line.trim())) {
      inFence = !inFence;
      out.push(line);
      continue;
    }

    if (!inFence && /^\s*::/.test(line)) {
      // Drop MDC block markers (::callout, ::card-group, ::steps, ::code-group, ::)
      continue;
    }

    out.push(line);
  }

  return out.join('\n').replace(/\n{3,}/g, '\n\n');
}

function cleanDocContent(content, item) {
  let text = content;
  if (item.extractSection) {
    text = item.extractSection(text);
  }

  // Remove YAML frontmatter
  text = text.replace(/^---[\s\S]*?---\s*/, '');

  // Strip Nuxt Content MDC wrappers while preserving inner markdown and code blocks
  text = stripMdcDirectives(text);

  // Remove leading top-level heading if present
  text = text.replace(/^#\s+[^\r\n]+[\r\n]*/, '');

  // Normalize internal doc route links to anchors inside llms-full.txt
  text = text.replace(/\[([^\]]+)\]\((\/(?:getting-started|domain-modeling|entity-traits|integrations|tutorials|reference)(?:\/[a-z0-9-]+)?)(?:#[a-z0-9-]+)?\)/gi, (match, title, route) => {
    for (const section of docSections) {
      for (const it of section.items) {
        if (it.route === route) {
          return `[${title}](#${it.anchor})`;
        }
      }
    }
    return match;
  });

  return text.trim();
}

function generateLlmsFull() {
  const lines = [
    '# Majal — Complete Documentation',
    '',
    '> Majal is a high-performance C# Roslyn source generator library for implementing Domain-Driven Design (DDD) patterns in .NET.',
    '',
    `Official documentation site: ${siteBaseUrl}/`,
    '',
    'This document contains the complete official documentation, tutorials, and reference guides for Majal, formatted for consumption by Large Language Models (LLMs).',
    '',
    '---',
    '',
    '## Table of Contents',
    ''
  ];

  for (const section of docSections) {
    lines.push(`### ${section.category}`);
    for (const item of section.items) {
      lines.push(`- [${item.title}](#${item.anchor})`);
    }
    lines.push('');
  }

  lines.push('---', '');

  for (const section of docSections) {
    for (const item of section.items) {
      const filePath = path.resolve(repoRootDir, item.file);
      if (!fs.existsSync(filePath)) {
        throw new Error(`Missing documentation source file: ${filePath}`);
      }

      const rawContent = fs.readFileSync(filePath, 'utf-8');
      const cleaned = cleanDocContent(rawContent, item);

      lines.push(`<!-- anchor: ${item.anchor} -->`);
      lines.push(`## [${section.category}] ${item.title}`);
      lines.push(`_Source: [${item.file}](https://github.com/Ayman-Elfaki/Majal/blob/main/${item.file})_`);
      lines.push('');
      lines.push(cleaned);
      lines.push('', '---', '');
    }
  }

  return lines.join('\n');
}

function generateLlms() {
  const lines = [
    '# Majal',
    '',
    '> C# Roslyn source generator library for Domain-Driven Design (DDD) patterns in .NET.',
    '',
    'Majal simplifies DDD in .NET applications by generating boilerplate at compile time using Roslyn source generators. It provides UUID v7 entity identity, aggregate root domain events and invariants, value objects, state machines, timelines, soft deletion, audit timestamps, multi-language translatables, scopes, sortables, modular monolith boundary enforcement, EF Core conventions, ASP.NET Core ProblemDetails helpers, and Data Protection column encryption.',
    '',
    `Docs site: ${siteBaseUrl}/`,
    '',
    '## Documentation',
    ''
  ];

  for (const section of docSections) {
    lines.push(`### ${section.category}`);
    for (const item of section.items) {
      lines.push(`- [${item.title}](${siteBaseUrl}${item.route}): ${item.description}`);
    }
    lines.push('');
  }

  lines.push('## Optional', '');
  lines.push(`- [Full Documentation](${siteBaseUrl}/llms-full.txt): Complete concatenated documentation for LLM consumption in a single file`);
  lines.push('');

  return lines.join('\n');
}

const llmsFullContent = generateLlmsFull();
const llmsContent = generateLlms();

const publicDir = path.resolve(repoRootDir, 'docs/public');
fs.mkdirSync(publicDir, { recursive: true });

const outputs = [
  { file: path.resolve(repoRootDir, 'llms-full.txt'), content: llmsFullContent },
  { file: path.resolve(repoRootDir, 'llms.txt'), content: llmsContent },
  { file: path.resolve(publicDir, 'llms-full.txt'), content: llmsFullContent },
  { file: path.resolve(publicDir, 'llms.txt'), content: llmsContent }
];

for (const out of outputs) {
  fs.writeFileSync(out.file, out.content, 'utf-8');
  console.log(`Generated: ${out.file} (${Buffer.byteLength(out.content)} bytes)`);
}
