/** Where a list is. Pages go by the last row seen and not by number, so rows that arrive meanwhile shift nothing. */
export function useCursor() {
  const cursor = ref<{ after?: string, before?: string }>({})

  function first() {
    cursor.value = {}
  }

  return { cursor, first }
}
