const endpoint = '/designer/drop-texture';
const images = new Map();

export function effectiveTexture(defaultPath, category, group) {
    return group?.DropTexturePath ?? category?.DropTexturePath ?? defaultPath;
}

// Match the game's HSV value lift for the six-tone grayscale art.
export function dropTint(rgb) {
    if (!rgb) return [1, 1, 1];
    const peak = Math.max(...rgb);
    const value = Math.max(peak, .65) * 255 / 189;
    return peak ? rgb.map(channel => channel * value / peak) : [value, value, value];
}

function imageFor(path) {
    if (!images.has(path)) {
        const image = new Image();
        image.src = endpoint + '?' + new URLSearchParams({path});
        images.set(path, image.decode().then(() => image));
    }
    return images.get(path);
}

export function previewTexture(container, path, tint) {
    const canvas = document.createElement('canvas');
    canvas.className = 'drop-preview';
    canvas.width = canvas.height = 66;
    canvas.title = path;
    canvas.setAttribute('aria-label', 'Pickup preview ' + path);
    container.append(canvas);
    imageFor(path).then(image => {
        const ctx = canvas.getContext('2d');
        ctx.imageSmoothingEnabled = false;
        ctx.drawImage(image, 0, 0, canvas.width, canvas.height);
        if (!tint) return;
        const pixels = ctx.getImageData(0, 0, canvas.width, canvas.height);
        const color = dropTint(tint);
        for (let i = 0; i < pixels.data.length; i += 4) {
            for (let j = 0; j < 3; j++) pixels.data[i + j] *= color[j];
        }
        ctx.putImageData(pixels, 0, 0);
    }).catch(() => {
        images.delete(path);
        canvas.replaceWith('PNG unavailable');
    });
}

export function texturePicker(wrapper, paths, current, inherited, change) {
    const path = current ?? inherited;
    const picker = document.createElement('div');
    picker.className = 'drop-picker';
    previewTexture(picker, path);
    const select = document.createElement('select');
    select.className = 'schema-input';
    if (inherited) select.add(new Option('Inherited · ' + inherited.split('/').pop(), ''));
    for (const texture of paths) {
        const filename = texture.split('/').pop();
        const label = texture.startsWith('res://') ? 'Bundled · ' + filename : texture.slice('user://item_drops/'.length);
        select.add(new Option(label, texture));
    }
    if (current && !paths.includes(current)) select.add(new Option('Unavailable · ' + current, current));
    select.value = current ?? '';
    select.title = path;
    select.addEventListener('change', () => change(select.value));
    const actions = document.createElement('div');
    const upload = document.createElement('button');
    upload.type = 'button';
    upload.className = 'schema-button';
    upload.textContent = 'Upload PNG';
    upload.title = 'Up to 4 MiB and 1024 × 1024 pixels';
    const input = document.createElement('input');
    input.type = 'file';
    input.accept = 'image/png,.png';
    input.hidden = true;
    upload.onclick = () => input.click();
    const status = document.createElement('span');
    status.setAttribute('role', 'alert');
    input.onchange = async () => {
        const file = input.files[0];
        if (!file) return;
        upload.disabled = true;
        status.textContent = 'Uploading…';
        try {
            if (file.size > 4 * 1024 * 1024) throw new Error('Choose a PNG up to 4 MiB.');
            const response = await fetch(endpoint + '?' + new URLSearchParams({filename: file.name}), {
                method: 'POST', headers: {'Content-Type': 'image/png'}, body: file,
            });
            const result = await response.json();
            if (!response.ok) throw new Error(result.detail || 'Upload failed.');
            if (!paths.includes(result.path)) paths.push(result.path);
            if (wrapper.isConnected) change(result.path);
        } catch (error) {
            status.textContent = error.message;
            input.value = '';
            upload.disabled = false;
        }
    };
    actions.append(upload, input);
    if (inherited) {
        const reset = document.createElement('button');
        reset.type = 'button';
        reset.className = 'schema-button';
        reset.textContent = 'Use default';
        reset.disabled = !current;
        reset.onclick = () => change('');
        actions.append(reset);
    }
    picker.append(select, actions, status);
    wrapper.append(picker);
    return select;
}
