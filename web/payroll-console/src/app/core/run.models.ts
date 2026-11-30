import { PayLine } from './payroll.models';

export interface MoneyTotal { currency: string; earnings: number; deductions: number; netPay: number; employerCost: number }
export interface RunListItem {
  reference?: string;
  id: string; payGroup: string; year: number; number: number; startDate: string; endDate: string; payDate: string; status: string;
  employees: number; errors: number; totals: MoneyTotal[];
}
export interface PayslipSummary {
  id: string; employeeId: string; employeeNumber: string; employeeName: string; department?: string; error?: string; warnings: number;
  totals: MoneyTotal[]; netChange: Record<string, number | null>;
}
export interface Run {
  run: RunListItem; ruleSetName?: string; rulesApproved: boolean; calculatedBy?: string; submittedBy?: string; approvedBy?: string;
  canApproveSelf: boolean; payslips: PayslipSummary[];
}
export interface UnitRow { recurringItemId: string; employeeNumber: string; employeeName: string; code: string; currency: string; rate: number; units?: number | null }
export interface Payslip {
  number?: string;
  id: string; employeeNumber: string; employeeName: string; department?: string; jobTitle?: string; error?: string;
  lines: PayLine[]; totals: MoneyTotal[]; warnings: string[]; trace: string[];
}
export interface ReportRow { group: string; currency: string; amount: number; employees: number }
export interface RunReport { byCode: ReportRow[]; netByDepartment: ReportRow[] }

export interface JournalLine { account: string; costCentre?: string; description: string; currency: string; debit: number; credit: number }
export interface Journal { lines: JournalLine[]; missing: string[] }

export function statusBadge(status: string): string {
  return status === 'Closed' ? 'badge-off' : status === 'Approved' ? 'badge-on' : status === 'Submitted' ? 'badge-warn' : 'badge-info';
}
