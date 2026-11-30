export interface Picker { id: string; employeeNumber: string; name: string; payGroupId: string; current: boolean }
export const pickerOptions = (list: Picker[]) => list.filter(e => e.current).map(e => ({ value: e.id, label: `${e.name} (${e.employeeNumber})` }));
export const today = () => new Date().toISOString().slice(0, 10);
export const money = (v: number) => v.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
