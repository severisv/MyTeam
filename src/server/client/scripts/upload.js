// Signed image upload directly to Cloudinary. The server sets window.cloudinaryUpload (see utils/Images.fs)

const INPUT = 'input.cloudinary-fileupload'

function showError(input) {
    const alert = document.createElement('div')
    alert.className = 'alert alert-danger cloudinary-error'
    alert.setAttribute('role', 'alert')
    alert.innerHTML = '<i class="fa fa-exclamation-triangle"></i> <span class="alert-content">Kunne ikke laste opp bildet. Prøv igjen.</span>'
        + '<button class="close" type="button" data-dismiss="alert">×</button>'
    input.closest('.form-file-upload-wrapper').after(alert)
}

function setFormField(form, name, value) {
    let field = form.querySelector(`input[name="${name}"]`)
    if (!field) {
        field = Object.assign(document.createElement('input'), { type: 'hidden', name })
        form.appendChild(field)
    }
    field.value = value
}

function uploaded(input, result) {
    const { cloudName } = window.cloudinaryUpload
    const path = `v${result.version}/${result.public_id}${result.format ? `.${result.format}` : ''}`

    document.querySelectorAll('.cloudinary-preview').forEach(preview => {
        const image = document.createElement('img')
        image.src = `https://res.cloudinary.com/${cloudName}/image/upload/c_fill/${path}`
        preview.replaceChildren(image)
    })

    // The stored format is the same as the one the jQuery plugin of Cloudinary wrote
    const field = input.dataset.cloudinaryField
    if (field && input.form) {
        setFormField(input.form, field, `${result.resource_type}/${result.type || 'upload'}/${path}#${result.signature}`)
    }

    document.querySelectorAll('input[name=ImageFull]').forEach(i => i.value = `image/upload/${path}`)
}

function upload(input, file) {
    const { cloudName, apiKey, timestamp, signature } = window.cloudinaryUpload
    document.querySelectorAll('.cloudinary-error').forEach(e => e.remove())

    const body = new FormData()
    body.append('api_key', apiKey)
    body.append('timestamp', timestamp)
    body.append('signature', signature)
    body.append('file', file)

    const request = new XMLHttpRequest()
    request.open('POST', `https://api.cloudinary.com/v1_1/${cloudName}/image/upload`)
    request.responseType = 'json'
    request.upload.onprogress = event => {
        document.querySelectorAll('.cloudinary-progress-bar')
            .forEach(bar => bar.style.width = `${Math.round(event.loaded * 100 / event.total)}%`)
    }
    request.onload = () => {
        if (request.status === 200 && request.response?.public_id) uploaded(input, request.response)
        else showError(input)
    }
    request.onerror = () => showError(input)
    request.send(body)
}

document.addEventListener('change', event => {
    const input = event.target
    if (!input.matches(INPUT) || !input.files.length) return
    upload(input, input.files[0])
    input.value = '' // So the same file can be chosen again
})

// Images can also be dropped anywhere on a page with an upload field
const isFileDrop = event => event.dataTransfer?.types.includes('Files') && document.querySelector(INPUT)

document.addEventListener('dragover', event => {
    if (isFileDrop(event)) event.preventDefault()
})

document.addEventListener('drop', event => {
    if (!isFileDrop(event)) return
    event.preventDefault()
    upload(document.querySelector(INPUT), event.dataTransfer.files[0])
})
