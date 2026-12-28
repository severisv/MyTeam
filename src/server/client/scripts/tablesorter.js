// Sorts table.tablesorter by clicking the headers, descending first. Shift-click adds a secondary column.

const collator = new Intl.Collator('nb', { numeric: true })
const clicks = new WeakMap() // header -> number of clicks
const sortColumns = new WeakMap() // table -> [{ header, descending }]
const originalOrder = new WeakMap() // row -> index

function toNumber(text) {
    const date = text.match(/^(\d{1,2})\.(\d{1,2})\.(\d{4})$/)
    if (date) return Date.UTC(date[3], date[2] - 1, date[1])
    const number = text.replace(/\s|,-$/g, '').replace(',', '.')
    return number === '' || isNaN(number) ? null : Number(number)
}

function compare(a, b) {
    const x = toNumber(a)
    const y = toNumber(b)
    return x !== null && y !== null ? x - y : collator.compare(a, b)
}

function sort(table, header, addColumn) {
    const count = clicks.get(header) || 0
    clicks.set(header, count + 1)
    const clicked = { header, descending: count % 2 === 0 }

    const previous = sortColumns.get(table) || []
    const columns = !addColumn ? [clicked]
        : previous.some(c => c.header === header) ? previous.map(c => c.header === header ? clicked : c)
            : [...previous, clicked]
    sortColumns.set(table, columns)

    table.querySelectorAll('thead th').forEach(th => th.classList.remove('headerSortUp', 'headerSortDown'))
    columns.forEach(c => c.header.classList.add(c.descending ? 'headerSortUp' : 'headerSortDown'))

    const body = table.tBodies[0]
    const text = (row, column) => row.cells[column.header.cellIndex]?.textContent.trim() ?? ''
    const rows = [...body.rows].sort((a, b) => {
        for (const column of columns) {
            const result = compare(text(a, column), text(b, column))
            if (result !== 0) return column.descending ? -result : result
        }
        return originalOrder.get(a) - originalOrder.get(b)
    })
    body.append(...rows)
}

// Waits until the other scripts have run, so React has hydrated the server rendered tables
document.addEventListener('DOMContentLoaded', () => {
    document.querySelectorAll('table.tablesorter').forEach(table => {
        table.querySelectorAll('thead th').forEach(th => th.classList.add('header'))
        Array.from(table.tBodies[0]?.rows ?? []).forEach((row, i) => originalOrder.set(row, i))
    })
})

const headerOf = event => event.target.closest('table.tablesorter thead th.header:not(.nosort)')

document.addEventListener('click', event => {
    const header = headerOf(event)
    if (header) sort(header.closest('table'), header, event.shiftKey)
})

// Prevents text selection when clicking repeatedly
document.addEventListener('mousedown', event => {
    if (headerOf(event)) event.preventDefault()
})
