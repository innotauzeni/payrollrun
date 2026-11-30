import { MoneyTotal } from './run.models';
import { Tag } from '../shared/resource-list.component';

export interface MyPayslip { reference?: string; id: string; year: number; number: number; payDate: string; totals: MoneyTotal[] }
export interface LeaveBalance { leaveTypeId: string; leaveType: string; earned: number; adjusted: number; taken: number; pending: number; balance: number }
export interface MyOverview {
  employeeNumber: string; name: string; department?: string; jobTitle?: string; hireDate: string; latestPayslip?: MyPayslip;
  leave: LeaveBalance[]; loans: { id: string; name: string; currency: string; balance: number; instalment: number; totalToRepay: number }[];
  pendingRequests: number; teamLeaveWaiting: number;
}
export interface MyOptions { leaveTypes: { id: string; name: string; isPaid: boolean }[]; banks: { id: string; name: string }[]; currencies: string[] }
export interface LeaveRow {
  number?: string; id: string; employeeNumber: string; employeeName: string; leaveType: string; startDate: string; endDate: string; days: number; status: string; note?: string; decidedBy?: string }
export interface MyLeave { mine: LeaveRow[]; team: LeaveRow[] }
export interface StaffRequest {
  number?: string;
  id: string; employeeNumber: string; employeeName: string; kind: string; summary: string; lines: string[][];
  details: { amount?: number; currency?: string; months?: number }; status: string; createdAt: string; decidedBy?: string; decisionNote?: string;
}
export const STATUS_TONE: Record<string, Tag['tone']> = { Pending: 'badge-warn', Approved: 'badge-on', Rejected: 'badge-bad', Cancelled: 'badge-off' };
export const KIND_NAME: Record<string, string> = { Loan: 'Loan', Overtime: 'Overtime', PersonalDetails: 'Personal details', BankAccount: 'Payment details' };
