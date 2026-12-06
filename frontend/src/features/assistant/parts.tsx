import { useState } from 'react'
import { Button } from '../../ui/Button'
import styles from './assistant.module.css'

export function PromptBox({ prompt }: { prompt: string }) {
  return <textarea className={`${styles.textarea} ${styles.prompt}`} rows={10} readOnly value={prompt} aria-label="Prompt" onFocus={(event) => event.currentTarget.select()} />
}

export function CopyButton({ text, label }: { text: string; label: string }) {
  const [copied, setCopied] = useState(false)
  const copy = async () => {
    await navigator.clipboard.writeText(text)
    setCopied(true)
    setTimeout(() => setCopied(false), 2000)
  }
  return (
    <Button variant="ghost" onClick={() => void copy()}>
      {copied ? 'Copiado' : label}
    </Button>
  )
}
