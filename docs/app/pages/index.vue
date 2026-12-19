<script setup lang="ts">
useSeoMeta({
  title: 'Majal — DDD Source Generators for .NET',
  titleTemplate: '%s',
  description: 'Implement Domain-Driven Design in C# with minimal boilerplate using Roslyn source generators, EF Core conventions, modular monolith boundaries, and ASP.NET Core helpers.'
})

const toast = useToast()

const installCommand = 'dotnet add package Majal'

async function copyInstall() {
  await navigator.clipboard.writeText(installCommand)
  toast.add({
    title: 'Copied to clipboard',
    description: installCommand,
    color: 'success',
    icon: 'i-lucide-check'
  })
}

const showcaseTabs = [
  {
    label: 'What You Write',
    icon: 'i-lucide-pen-line',
    slot: 'write' as const
  },
  {
    label: 'What Majal Generates',
    icon: 'i-lucide-sparkles',
    slot: 'generated' as const
  }
]

const youWriteCode = `using Majal;

public sealed record OrderPlaced(Guid OrderId) : IDomainEvent;

[Aggregate, Auditable, SoftDeletable]
public sealed partial class Order
{
    public string Number { get; private set; } = string.Empty;

    [References<Customer>]
    public Guid CustomerId { get; private init; }

    [Encapsulated]
    public partial IReadOnlyList<OrderLine> Lines { get; }

    public static Order Place(Guid customerId, string number)
    {
        var order = new Order
        {
            CustomerId = Guard.NotEmpty(customerId, nameof(customerId)),
            Number = Guard.NotBlank(number, nameof(number))
        };
        order.Raise(new OrderPlaced(order.Id));
        return order;
    }

    partial void EnsureInvariants() =>
        Guard.Against(_lines.Count == 0, "Order needs a line.", "order_empty");
}`

const generatedCode = `partial class Order : IEntity<Guid>, IAggregate<IDomainEvent>,
    IAuditable, ISoftDeletable, IComparable<Order>
{
    // Time-ordered UUID v7 id assigned in code (no DB round-trip)
    public Guid Id { get; private init; } = Guid.CreateVersion7();

    // Identity equality & comparison
    public override bool Equals(object? obj) => ...
    public static bool operator ==(Order? a, Order? b) => ...
    public override int GetHashCode() => ...

    // Optimistic concurrency token & domain event queue
    public uint Version { get; private set; }
    public IReadOnlyCollection<IDomainEvent> DomainEvents { get; }
    public IReadOnlyList<IDomainEvent> DequeueDomainEvents();
    protected void Raise(IDomainEvent domainEvent);
    protected void Touch();

    // Auditing & soft-deletion (stamped on save via TimeProvider)
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? DeletedAt { get; private set; }
    public bool IsDeleted => DeletedAt is not null;
    public void Delete(DateTimeOffset now);
    public void Restore();

    // Encapsulated collection backing field
    private readonly List<OrderLine> _lines = new();
    public partial IReadOnlyList<OrderLine> Lines => _lines;
}`

const buildingBlocks = [
  {
    title: 'Entities',
    description: 'UUID v7 ids assigned in code, identity equality, comparison helpers, generated foreign keys, and [Encapsulated] collections.',
    icon: 'i-lucide-fingerprint',
    to: '/domain-modeling/entities'
  },
  {
    title: 'Aggregates',
    description: 'Domain event queues, in-save reactions, child-change Touch(), optimistic concurrency Version, and EnsureInvariants().',
    icon: 'i-lucide-boxes',
    to: '/domain-modeling/aggregates'
  },
  {
    title: 'Value Objects',
    description: 'Single-value [ValueObject<T>], enum wrappers with static fields, and multi-property structural equality with JSON & EF converters.',
    icon: 'i-lucide-gem',
    to: '/domain-modeling/value-objects'
  },
  {
    title: 'State Machines',
    description: 'Declare valid enum transitions with [StateMachine] and [TransitionsTo]; get TransitionTo, CanTransitionTo, and NextStates.',
    icon: 'i-lucide-git-branch',
    to: '/domain-modeling/state-machines'
  },
  {
    title: 'Timelines',
    description: 'Append-only lifecycle history with Actor tracking, stored cleanly in a single JSON column with zero extra tables.',
    icon: 'i-lucide-history',
    to: '/domain-modeling/timelines'
  },
  {
    title: 'Errors & Outcome<T>',
    description: 'Guard invariants, snake_case error code catalogs, DomainException hierarchy, and .NET 11 C# 15 union Outcome<T>.',
    icon: 'i-lucide-shield-alert',
    to: '/domain-modeling/errors-and-outcomes'
  },
  {
    title: 'Auditables',
    description: 'CreatedAt and UpdatedAt timestamps stamped once per save from an injected TimeProvider — never set by callers.',
    icon: 'i-lucide-clock',
    to: '/entity-traits/auditables'
  },
  {
    title: 'Soft Deletes',
    description: 'DeletedAt, idempotent Delete/Restore, named query filter, cascade safety, and automatically filtered unique indexes.',
    icon: 'i-lucide-archive',
    to: '/entity-traits/soft-deletes'
  },
  {
    title: 'Translatables',
    description: 'Translation rows with [Translatable<TLocale>] plus inline LocalizedText and Localized<T> JSON value records.',
    icon: 'i-lucide-languages',
    to: '/entity-traits/translatables'
  },
  {
    title: 'Scopes',
    description: 'Multi-tenant, branch, and owner isolation via [ScopeKey], [ScopeRoot], named scope filters, and write validation.',
    icon: 'i-lucide-lock-keyhole',
    to: '/entity-traits/scopes'
  },
  {
    title: 'Sortables',
    description: 'User-defined ordering with SortOrder, MoveTo(int), and batched single-statement ReorderAsync.',
    icon: 'i-lucide-arrow-up-down',
    to: '/entity-traits/sortables'
  },
  {
    title: 'Modular Monoliths',
    description: 'Declare [Module] schemas, compile-time boundary checks (MJ022–MJ026), [Settings], and attribute-based DI registration.',
    icon: 'i-lucide-layout-grid',
    to: '/integrations/modularity'
  }
]

const packages = [
  {
    title: 'Majal',
    description: 'Core attributes, interfaces, Guard, Outcome<T>, and Roslyn source generators + analyzers. Zero runtime bloat.',
    icon: 'i-lucide-package',
    badge: 'Core',
    to: '/getting-started/packages'
  },
  {
    title: 'Majal.EntityFrameworkCore',
    description: 'MajalDbContext, UseMajal, conventions, save pipeline, domain event reactions, keyset paging, and C# 15 unions.',
    icon: 'i-lucide-database',
    badge: '.NET 10 & 11',
    to: '/integrations/ef-core'
  },
  {
    title: 'Majal.AspNetCore',
    description: 'RFC 7807 ProblemDetails exception handler, Outcome<T>.ToHttpResult(), and automatic read-only GET/HEAD/OPTIONS contexts.',
    icon: 'i-lucide-globe',
    badge: 'Opt-in',
    to: '/integrations/aspnetcore'
  },
  {
    title: 'Majal.DataProtection',
    description: 'Transparent column-level encryption for [Protected] string properties using ASP.NET Core Data Protection.',
    icon: 'i-lucide-shield-check',
    badge: 'Opt-in',
    to: '/integrations/data-protection'
  },
  {
    title: 'Majal.Modularity',
    description: 'Unified AddMajal() builder, IMajalModule orchestration, topological DI wiring, and typed database settings.',
    icon: 'i-lucide-blocks',
    badge: 'Opt-in',
    to: '/integrations/modularity'
  }
]

const tutorials = [
  {
    title: '1. Build Your First Domain',
    description: 'Model an Order aggregate with value objects, Guard rules, EnsureInvariants(), and FakeTimeProvider unit tests.',
    icon: 'i-lucide-hammer',
    badge: 'Beginner · 15 min',
    to: '/tutorials/build-your-first-domain'
  },
  {
    title: '2. EF Core & Minimal APIs',
    description: 'Wire MajalDbContext, AddMajal(), RFC 7807 ProblemDetails, keyset pagination, and Outcome<T>.ToHttpResult().',
    icon: 'i-lucide-server',
    badge: 'Beginner · 20 min',
    to: '/tutorials/ef-core-and-api'
  },
  {
    title: '3. Order Workflow & Reactions',
    description: 'Add a [StateMachine], append-only [Timeline], in-save IDomainEventReaction, and AfterCommit publishing.',
    icon: 'i-lucide-workflow',
    badge: 'Intermediate · 20 min',
    to: '/tutorials/order-workflow-state-machine'
  },
  {
    title: '4. Multi-Tenant Localized SaaS',
    description: 'Build a scoped, multi-language catalog using [ScopeKey], [Translatable], [SoftDeletable], [Sortable], and [Cached].',
    icon: 'i-lucide-building-2',
    badge: 'Intermediate · 25 min',
    to: '/tutorials/multi-tenant-localized-saas'
  },
  {
    title: '5. Modular Monolith Architecture',
    description: 'Split a monolith with [Module], schema isolation, [References<T>], boundary diagnostics, [Settings], and [Protected].',
    icon: 'i-lucide-network',
    badge: 'Advanced · 30 min',
    to: '/tutorials/modular-monolith'
  }
]
</script>

<template>
  <div>
    <UPageHero
      title="Domain-Driven Design without the boilerplate"
      description="Majal is a C# Roslyn source generator suite for .NET 10 & 11 that turns concise domain attributes into UUID v7 entities, aggregates, value objects, state machines, timelines, EF Core conventions, and modular monolith guardrails."
      :links="[
        {
          label: 'Get Started',
          to: '/getting-started',
          icon: 'i-lucide-rocket',
          size: 'lg'
        },
        {
          label: 'Follow the Tutorials',
          to: '/tutorials',
          color: 'neutral',
          variant: 'subtle',
          trailingIcon: 'i-lucide-arrow-right',
          size: 'lg'
        }
      ]"
    >
      <template #headline>
        <UBadge
          color="primary"
          variant="subtle"
          size="md"
          icon="i-lucide-sparkles"
          class="rounded-full"
        >
          .NET 10 &amp; .NET 11 · C# 15 Unions · Zero Reflection
        </UBadge>
      </template>

      <div class="mx-auto max-w-4xl w-full mt-2">
        <div class="flex justify-center mb-6">
          <button
            type="button"
            class="inline-flex items-center gap-2.5 rounded-lg border border-default bg-elevated px-4 py-2 font-mono text-sm text-default hover:border-accented hover:bg-accented transition-colors cursor-pointer"
            @click="copyInstall"
          >
            <span class="text-primary select-none">$</span>
            <span>{{ installCommand }}</span>
            <UIcon
              name="i-lucide-copy"
              class="size-4 text-muted"
            />
          </button>
        </div>

        <UCard
          :ui="{ body: 'p-0 sm:p-0' }"
          class="overflow-hidden border border-default shadow-xl text-left"
        >
          <UTabs
            :items="showcaseTabs"
            variant="link"
            :ui="{ list: 'px-4 pt-2 border-b border-default bg-elevated' }"
            class="w-full"
          >
            <template #write>
              <pre class="overflow-x-auto p-5 text-xs sm:text-sm font-mono leading-relaxed text-default bg-default"><code>{{ youWriteCode }}</code></pre>
            </template>

            <template #generated>
              <pre class="overflow-x-auto p-5 text-xs sm:text-sm font-mono leading-relaxed text-default bg-default"><code>{{ generatedCode }}</code></pre>
            </template>
          </UTabs>
        </UCard>
      </div>
    </UPageHero>

    <UPageSection
      id="building-blocks"
      headline="Core Generators"
      title="Every DDD building block, generated at compile time"
      description="No reflection, no runtime proxies, no EF Core attributes polluting your domain layer. Every rule is enforced by Roslyn analyzers right in your IDE."
    >
      <UPageGrid>
        <UPageCard
          v-for="item in buildingBlocks"
          :key="item.to"
          :title="item.title"
          :description="item.description"
          :icon="item.icon"
          :to="item.to"
          spotlight
        />
      </UPageGrid>
    </UPageSection>

    <UPageSection
      id="ecosystem"
      headline="Modular Packages"
      title="Opt in to only the integrations you need"
      description="Majal.Abstractions has zero external dependencies. Persistence, ASP.NET Core, Data Protection, and Modularity ship in clean, focused packages."
    >
      <UPageGrid>
        <UPageCard
          v-for="pkg in packages"
          :key="pkg.title"
          :title="pkg.title"
          :description="pkg.description"
          :icon="pkg.icon"
          :to="pkg.to"
        >
          <template #header>
            <UBadge
              :label="pkg.badge"
              color="secondary"
              variant="subtle"
              size="xs"
            />
          </template>
        </UPageCard>
      </UPageGrid>
    </UPageSection>

    <UPageSection
      id="tutorials"
      headline="Step-by-Step"
      title="Hands-on tutorial track"
      description="Go from an empty .NET project to a production-grade modular monolith exercising every Majal feature alongside the EShop sample."
    >
      <UPageGrid>
        <UPageCard
          v-for="tut in tutorials"
          :key="tut.to"
          :title="tut.title"
          :description="tut.description"
          :icon="tut.icon"
          :to="tut.to"
          variant="subtle"
        >
          <template #header>
            <UBadge
              :label="tut.badge"
              color="primary"
              variant="soft"
              size="xs"
            />
          </template>
        </UPageCard>
      </UPageGrid>
    </UPageSection>

    <UPageSection>
      <UPageCTA
        title="Ready to simplify your domain layer?"
        description="Install Majal from NuGet, explore the full-stack EShop sample (ASP.NET Core + Wolverine + Nuxt UI), or feed llms-full.txt straight into your AI coding assistant."
        variant="subtle"
        :links="[
          {
            label: 'Read the Docs',
            to: '/getting-started',
            icon: 'i-lucide-book-open'
          },
          {
            label: 'Explore EShop Sample',
            to: 'https://github.com/Ayman-Elfaki/Majal/tree/main/samples/EShop',
            target: '_blank',
            color: 'neutral',
            variant: 'outline',
            icon: 'i-lucide-code-2'
          },
          {
            label: 'Star on GitHub',
            to: 'https://github.com/Ayman-Elfaki/Majal',
            target: '_blank',
            color: 'neutral',
            variant: 'ghost',
            icon: 'i-simple-icons-github'
          }
        ]"
      />
    </UPageSection>
  </div>
</template>
