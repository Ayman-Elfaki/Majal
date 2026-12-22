import type { FetchError } from 'ofetch'

/**
 * Runs something that changes data, one at a time, and says how it went. What the API refuses, it explains itself: each
 * refusal and each wrong field has a message.
 */
export function useAction() {
  const toast = useToast()
  const running = ref(false)

  async function run(title: string, act: () => Promise<unknown>): Promise<boolean> {
    if (running.value) return false
    running.value = true
    try {
      await act()
      toast.add({ title, color: 'success' })
      return true
    } catch (error) {
      toast.add({ title: 'That did not work', description: problemOf(error), color: 'error' })
      return false
    } finally {
      running.value = false
    }
  }

  return { run, running }
}

function problemOf(error: unknown): string {
  const problem = (error as FetchError<EshopProblem>).data
  return problem?.errors?.map(e => `${e.field}: ${e.message}`).join(' ') || problem?.detail || problem?.title || String(error)
}
