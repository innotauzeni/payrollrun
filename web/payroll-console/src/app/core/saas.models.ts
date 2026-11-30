import { Tag } from '../shared/resource-list.component';

export interface Opening {
  id: string; employeeId: string; employeeNumber: string; employeeName: string; year: number; throughMonth: number; currency: string;
  gross: number; benefits: number; taxable: number; nssaEmployee: number; paye: number; aidsLevy: number; bonusExempt: number; pensionDeducted: number;
}
export interface OpeningImport { imported: boolean; payRows: number; leaveBalances: number; loans: number; errors: { sheet: string; row: number; column: string; message: string }[] }

export interface Plan {
  id: string; name: string; description?: string; currency: string; monthlyFee: number; feePerEmployee: number; maxEmployees?: number;
  isPublic: boolean; isActive: boolean; companies?: number;
}
export interface Subscription {
  clientId: string; companyName: string; planId?: string; planName?: string; state: string; trialEndsOn?: string; paidThrough?: string; coveredUntil?: string;
  employees: number; maxEmployees?: number; currency?: string; monthlyCharge: number;
}
export interface Invoice {
  id: string; companyName: string; number: string; planName: string; periodStart: string; periodEnd: string; employees: number; currency: string; amount: number;
  status: string; createdAt: string; paidAt?: string; paymentMethod?: string; paymentReference?: string; paymentStarted: boolean;
}
export interface Billing { subscription: Subscription; invoices: Invoice[]; onlinePayment: boolean }
export interface PlatformSettings { signUpEnabled: boolean; trialDays: number; graceDays: number }
export interface SignUpOptions { enabled: boolean; trialDays: number; plans: Plan[] }

export const STATE_TONE: Record<string, Tag['tone']> = { None: 'badge-off', Free: 'badge-info', Trial: 'badge-info', Active: 'badge-on', Grace: 'badge-warn', Lapsed: 'badge-bad' };
export const INVOICE_TONE: Record<string, Tag['tone']> = { Open: 'badge-warn', Paid: 'badge-on', Void: 'badge-off' };
export const STATE_NAME: Record<string, string> = { None: 'No plan', Free: 'Free', Trial: 'Free trial', Active: 'Paid up', Grace: 'Payment due', Lapsed: 'Run out' };

const number = (v: number) => v.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
export const amount = number;
export const price = (p: Plan) => `${p.currency} ${number(p.monthlyFee)} a month` + (p.feePerEmployee ? ` + ${number(p.feePerEmployee)} per employee` : '');
