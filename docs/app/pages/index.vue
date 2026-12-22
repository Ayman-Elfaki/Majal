<script setup lang="ts">
useSeoMeta({
  title: 'Majal: typed-state aggregates and feature slices for .NET',
  titleTemplate: '%s',
  description: 'An opinionated library for the domain and application layer of .NET 11, in which illegal states do not compile.'
})

const toast = useToast()

const installCommand = 'dotnet add package Majal.AspNetCore --prerelease'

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
    label: 'An aggregate',
    icon: 'i-lucide-boxes',
    slot: 'aggregate' as const
  },
  {
    label: 'A feature',
    icon: 'i-lucide-layers',
    slot: 'feature' as const
  }
]

// DocsTests compiles these two.
const aggregateCode = `[Aggregate]
public closed partial record Order
{
    public OrderId Id { get; private init; }

    public Money Total { get; private init; }

    [Factory]
    public static Decision<Open> Place(Money total) => Start.Open(OrderId.New(), total);

    [State("open")]
    public sealed partial record Open : Order
    {
        [Transition]
        public Decision<Paid> Pay(PaymentId payment, Money amount) => amount == Total
            ? Become.Paid(payment).Raise(new OrderPaid(Id, amount))
            : Refuse("wrong_amount", $"The order costs {Total}.");
    }

    // It has a payment, and no Pay() to call twice.
    [State("paid")]
    public sealed partial record Paid : Order
    {
        public PaymentId Payment { get; private init; }
    }
}`

const featureCode = `[Feature]
public static partial class PayOrder
{
    [Post("/orders/{id}/pay"), Authorize<IsCashier>]
    public sealed record Request(OrderId Id, PaymentId Payment, Money Amount);

    [Handle]
    private static Decision<Order.Paid> Handle(Request request, [Load] Order.Open order) =>
        order.Pay(request.Payment, request.Amount);
}

// 204  paid, saved, and OrderPaid is on its way
// 400  every wrong field at once
// 401, 403  not a cashier
// 404  no such order
// 409  it is not open, or somebody else was faster
// 422  wrong_amount`

const features = [
  {
    title: 'Aggregates',
    description: 'Immutable records with one type per state. What a state cannot do, it does not have.',
    icon: 'i-lucide-boxes',
    to: '/domain/aggregates'
  },
  {
    title: 'Decisions',
    description: 'A new state with its events, or a refusal with a code. No exceptions for business rules.',
    icon: 'i-lucide-git-branch',
    to: '/domain/decisions'
  },
  {
    title: 'Values and ids',
    description: 'Checked once, when they are made, and converted for JSON and the database.',
    icon: 'i-lucide-gem',
    to: '/domain/value-objects'
  },
  {
    title: 'Features',
    description: 'Trigger, input, guard and handler in one file. Loading, saving and status codes are the same for all.',
    icon: 'i-lucide-layers',
    to: '/application/features'
  },
  {
    title: 'Modules',
    description: 'Boundaries inside one application, checked by the compiler as you type.',
    icon: 'i-lucide-layout-grid',
    to: '/application/modules'
  },
  {
    title: 'Background work',
    description: 'Jobs and followers of events that go out with the commit, in memory or on Wolverine.',
    icon: 'i-lucide-clock',
    to: '/application/background-work'
  },
  {
    title: 'Workflows',
    description: 'Processes that wait for events and do not wait forever. Forgetting a late payment does not compile.',
    icon: 'i-lucide-workflow',
    to: '/application/workflows'
  },
  {
    title: 'EF Core',
    description: 'Immutable aggregates, ordinary updates. LINQ over generated rows, migrations as you know them.',
    icon: 'i-lucide-database',
    to: '/infrastructure/ef-core'
  },
  {
    title: 'Testing',
    description: 'Given, when and then through the real pipeline, on a clock that the test turns.',
    icon: 'i-lucide-flask-conical',
    to: '/infrastructure/testing'
  }
]
</script>

<template>
  <div>
    <UPageHero
      title="Illegal states do not compile"
      description="Majal is an opinionated library for the domain and the application layer of a .NET system. You write aggregates and features as plain C# with attributes; source generators and analyzers do the rest."
      :links="[
        {
          label: 'Your first slice',
          to: '/getting-started/first-slice',
          icon: 'i-lucide-rocket',
          size: 'lg'
        },
        {
          label: 'Introduction',
          to: '/getting-started',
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
          class="rounded-full"
        >
          4.0 alpha · .NET 11 · C# 15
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
            <template #aggregate>
              <pre class="overflow-x-auto p-5 text-xs sm:text-sm font-mono leading-relaxed text-default bg-default"><code>{{ aggregateCode }}</code></pre>
            </template>

            <template #feature>
              <pre class="overflow-x-auto p-5 text-xs sm:text-sm font-mono leading-relaxed text-default bg-default"><code>{{ featureCode }}</code></pre>
            </template>
          </UTabs>
        </UCard>
      </div>
    </UPageHero>

    <UPageSection
      title="What is in it"
      description="Each part does one thing in one way, and they fit together."
    >
      <UPageGrid>
        <UPageCard
          v-for="item in features"
          :key="item.to"
          :title="item.title"
          :description="item.description"
          :icon="item.icon"
          :to="item.to"
          spotlight
        />
      </UPageGrid>
    </UPageSection>

    <UPageSection>
      <UPageCTA
        title="See it in a whole application"
        description="The sample is a shop in three modules, with a workflow for its checkout, tests, and a web application typed from its OpenAPI document."
        variant="subtle"
        :links="[
          {
            label: 'The shop',
            to: 'https://github.com/Ayman-Elfaki/Majal/tree/main/samples/EShop',
            target: '_blank',
            icon: 'i-lucide-code-2'
          },
          {
            label: 'Limits',
            to: '/reference/limits',
            color: 'neutral',
            variant: 'outline',
            icon: 'i-lucide-book-open'
          }
        ]"
      />
    </UPageSection>
  </div>
</template>
