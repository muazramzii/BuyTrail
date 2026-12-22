import type { ScoringWeights } from '@/api/types'
import { Field } from '@/components/field'

export const criteria = [['price', 'Price'], ['delivery', 'Delivery'], ['warranty', 'Warranty'], ['paymentTerms', 'Payment terms']] as const
export const weightTotal = (w: ScoringWeights) => criteria.reduce((total, [key]) => total + (w[key] || 0), 0)

export function WeightsEditor({ value, onChange, error }: { value: ScoringWeights; onChange: (value: ScoringWeights) => void; error?: string }) {
  const total = weightTotal(value)
  return (
    <fieldset>
      <legend className="mb-1 text-[0.8125rem] font-medium">Scoring weights (%)</legend>
      <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
        {criteria.map(([key, label]) => (
          <Field key={key} label={label}>
            {(c) => <input {...c} type="number" inputMode="numeric" min={0} max={100} value={Number.isNaN(value[key]) ? '' : value[key]} onChange={(e) => onChange({ ...value, [key]: e.target.valueAsNumber })} />}
          </Field>
        ))}
      </div>
      <p className={`mt-1 text-[0.8125rem] ${total === 100 && !error ? 'text-muted' : 'text-bad'}`} role={total === 100 ? undefined : 'alert'}>
        {error ?? (total === 100 ? 'The weights add up to 100.' : `The weights add up to ${total}. They must add up to 100.`)}
      </p>
    </fieldset>
  )
}
