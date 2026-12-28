// Popovers on a.mt-popover, using the markup that base/popover.less styles. The content is plain text.

let current = null // { anchor, popover, observer }

function position(anchor, popover) {
    const placement = anchor.dataset.placement || 'right'
    const target = anchor.getBoundingClientRect()
    const horizontal = placement === 'left' || placement === 'right'

    const left = {
        left: target.left - popover.offsetWidth,
        right: target.right
    }[placement] ?? target.left + (target.width - popover.offsetWidth) / 2
    popover.style.left = `${left + window.scrollX}px`

    // Measured after moving, as the width shrinks near the edge of the window
    const { offsetWidth: width, offsetHeight: height } = popover
    let top = {
        top: target.top - height,
        bottom: target.bottom
    }[placement] ?? target.top + (target.height - height) / 2

    // Keeps the popover inside the window, with the arrow still pointing at the anchor
    const start = horizontal ? top : left
    const size = horizontal ? height : width
    const shift = Math.max(0, -start) - Math.max(0, start + size - (horizontal ? window.innerHeight : document.documentElement.clientWidth))
    if (horizontal) top += shift
    else popover.style.left = `${left + shift + window.scrollX}px`
    popover.querySelector('.arrow').style[horizontal ? 'top' : 'left'] = `${50 * (1 - 2 * shift / size)}%`

    popover.style.top = `${top + window.scrollY}px`
}

function hide() {
    if (!current) return
    const { anchor, popover, observer } = current
    current = null
    observer.disconnect()
    anchor.removeAttribute('aria-describedby')
    popover.classList.remove('in')
    setTimeout(() => popover.remove(), 150)
}

function show(anchor) {
    if (current?.anchor === anchor || !anchor.dataset.content) return
    hide()

    const popover = document.createElement('div')
    popover.id = 'mt-popover'
    popover.className = `popover fade ${anchor.dataset.placement || 'right'}`
    popover.setAttribute('role', 'tooltip')
    popover.innerHTML = '<div class="arrow"></div><div class="popover-content"></div>'
    popover.lastChild.textContent = anchor.dataset.content
    popover.style.display = 'block'
    document.body.appendChild(popover)
    anchor.setAttribute('aria-describedby', popover.id)
    position(anchor, popover)
    popover.classList.add('in')

    const observer = new MutationObserver(() => {
        if (!anchor.isConnected) hide()
    })
    observer.observe(document.body, { childList: true, subtree: true })
    current = { anchor, popover, observer }
}

const anchorOf = event => event.target.closest('a.mt-popover')
const isEnteringOrLeaving = (event, anchor) => !anchor.contains(event.relatedTarget)

document.addEventListener('mouseover', event => {
    const anchor = anchorOf(event)
    if (anchor && isEnteringOrLeaving(event, anchor)) show(anchor)
})

document.addEventListener('mouseout', event => {
    const anchor = anchorOf(event)
    if (anchor && isEnteringOrLeaving(event, anchor)) hide()
})

// Keyboard focus only. Mouse clicks also focus the link, but hovering handles those
document.addEventListener('focusin', event => {
    const anchor = anchorOf(event)
    if (anchor?.matches(':focus-visible')) show(anchor)
})

document.addEventListener('focusout', event => {
    if (anchorOf(event)) hide()
})
