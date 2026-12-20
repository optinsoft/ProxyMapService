export function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) {
    return '0 B'
  }

  const labels = ['B', 'KB', 'MB', 'GB', 'TB', 'PB']
  const i = Math.floor(Math.log(bytes) / Math.log(1024))

  if (i >= labels.length) {
    return `${(bytes / Math.pow(1024, labels.length - 1)).toFixed(2)} ${labels[labels.length - 1]}`
  }

  const value = bytes / Math.pow(1024, i)

  let decimals = 0;
  if (i === 1 || i === 2) {
    decimals = 1;
  } else if (i > 2) {
    decimals = 2
  }

  const formattedValue = value.toFixed(decimals).replace(/\.0+$/, '')

  return `${formattedValue} ${labels[i]}`
}

export function formatDuration(ms: number): string {
  if (!Number.isFinite(ms) || ms <= 0) {
    return '0 ms'
  }

  const i = Math.floor(Math.log(ms) / Math.log(1000))
  if ( i > 0) {
    return `${(ms / 1000).toFixed(2)} s`
  }

  return `${ms} ms`
}
