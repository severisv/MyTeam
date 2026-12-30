import 'font-awesome/css/font-awesome.css'
import '../stylesheets/base/index.less'
import '../stylesheets/style.less'
import './popover'
import './tablesorter'
import './upload'


// All listeners are delegated from the document, so they also work for elements rendered by React

const SLIDE_DURATION = 300
const COLLAPSE_DURATION = 350 // Matches the transition on .collapsing in base/collapse.less


// Collapse
function collapseTargets(trigger) {
    const selector = trigger.getAttribute('data-target') || trigger.getAttribute('href')
    if (!selector.startsWith('#')) return [...document.querySelectorAll(selector)]
    // Ids can start with a digit, which querySelector doesn't accept
    const element = document.getElementById(selector.slice(1))
    return element ? [element] : []
}

function toggleCollapse(trigger) {
    collapseTargets(trigger)
        .filter(target => !target.classList.contains('collapsing'))
        .forEach(target => {
            const open = !target.classList.contains('in')

            target.style.height = open ? '0' : `${target.offsetHeight}px`
            target.classList.remove('collapse', 'in')
            target.classList.add('collapsing')
            target.setAttribute('aria-expanded', open)
            trigger.classList.toggle('collapsed', !open)
            trigger.setAttribute('aria-expanded', open)
            const height = open ? target.scrollHeight : 0
            target.offsetHeight // Reflow, so the transition has a height to start from
            target.style.height = `${height}px`

            setTimeout(() => {
                target.classList.remove('collapsing')
                target.classList.add('collapse')
                target.classList.toggle('in', open)
                target.style.height = ''
            }, COLLAPSE_DURATION)
        })
}


// Dropdown
function setDropdown(toggle, open) {
    toggle.parentElement.classList.toggle('open', open)
    toggle.setAttribute('aria-expanded', open)
}

function closeDropdowns() {
    document.querySelectorAll('.open > [data-toggle="dropdown"]').forEach(toggle => setDropdown(toggle, false))
}

function toggleDropdown(toggle) {
    const open = !toggle.parentElement.classList.contains('open')
    closeDropdowns()
    if (open) {
        toggle.focus()
        setDropdown(toggle, true)
    }
}

function handleDropdownKey(event) {
    const element = event.target.closest('[data-toggle="dropdown"], .dropdown-menu')
    if (!element || !['Escape', 'ArrowUp', 'ArrowDown', ' '].includes(event.key) || event.target.matches('input, textarea')) return

    event.preventDefault()
    const parent = element.parentElement
    const toggle = parent.querySelector('[data-toggle="dropdown"]')
    const isOpen = parent.classList.contains('open')

    if (isOpen === (event.key === 'Escape')) {
        if (isOpen) toggle.focus()
        toggleDropdown(toggle)
        return
    }

    const items = [...parent.querySelectorAll('.dropdown-menu li:not(.disabled) a')]
    let index = items.indexOf(event.target)
    if (event.key === 'ArrowUp' && index > 0) index--
    if (event.key === 'ArrowDown' && index < items.length - 1) index++
    items[Math.max(index, 0)]?.focus()
}


// Slide down
const focusedSlideDowns = new WeakSet()

function slide(element, open) {
    if (!open && element.style.display !== 'block') return

    element.getAnimations().forEach(animation => animation.cancel())
    element.style.display = 'block'
    element.style.overflow = 'hidden'

    const style = getComputedStyle(element)
    const full = {
        height: `${element.offsetHeight}px`,
        paddingTop: style.paddingTop,
        paddingBottom: style.paddingBottom,
        marginTop: style.marginTop,
        marginBottom: style.marginBottom
    }
    const none = { height: 0, paddingTop: 0, paddingBottom: 0, marginTop: 0, marginBottom: 0 }

    element.animate(open ? [none, full] : [full, none], { duration: SLIDE_DURATION, easing: 'ease-in-out' }).onfinish = () => {
        element.style.overflow = ''
        if (!open) element.style.display = ''
    }
}

function toggleSlideDown(parent) {
    if (focusedSlideDowns.has(parent)) {
        focusedSlideDowns.delete(parent)
        parent.blur()
    } else {
        focusedSlideDowns.add(parent)
        slide(document.querySelector(parent.dataset.submenu), true)
    }
}


document.addEventListener('click', event => {
    const closest = selector => event.target.closest(selector)

    const dropdownToggle = closest('[data-toggle="dropdown"]')
    if (dropdownToggle) {
        event.preventDefault()
        toggleDropdown(dropdownToggle)
    } else {
        closeDropdowns()
    }

    const collapseToggle = closest('[data-toggle="collapse"]')
    if (collapseToggle) {
        if (!collapseToggle.hasAttribute('data-target')) event.preventDefault()
        toggleCollapse(collapseToggle)
    }

    // Hidden rather than removed, as React may own the element
    const dismiss = closest('[data-dismiss="alert"]')
    if (dismiss) dismiss.closest('.alert').style.display = 'none'

    const slideDownParent = closest('.slide-down-parent')
    if (slideDownParent) toggleSlideDown(slideDownParent)

    // Active links
    const navItem = closest('ul.nav li')
    if (navItem) {
        [...navItem.parentElement.children].forEach(item => item.classList.toggle('active', item === navItem))
    }
})

document.addEventListener('keydown', handleDropdownKey)

// Keeps the focus on the submenu parent, so the submenu doesn't close before the click on its link
document.addEventListener('mousedown', event => {
    if (event.target.closest('.slide-down-child')) event.preventDefault()
})

document.addEventListener('focusout', event => {
    const parent = event.target.closest('.slide-down-parent')
    if (parent) {
        focusedSlideDowns.delete(parent)
        slide(document.querySelector(parent.dataset.submenu), false)
    }
})

// Select links
document.addEventListener('change', event => {
    if (event.target.matches('.linkSelect')) window.location = event.target.value
})
