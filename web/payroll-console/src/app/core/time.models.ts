export interface Shift { id: string; code: string; name: string; start: string; end: string; breakMinutes: number; graceMinutes: number; paidHours: number; isActive: boolean }
export interface Pattern { id: string; code: string; name: string; days: (string | null)[]; isActive: boolean }
export interface TimeSettings { minimumOvertimeMinutes: number; roundMinutes: number; countEarlyArrival: boolean; overtimeCodeId: string | null; premiumCodeId: string | null }
export interface TimeSetup { shifts: Shift[]; patterns: Pattern[]; settings: TimeSettings; unitCodes: { id: string; name: string }[] }
export interface Person { employeeId: string; employeeNumber: string; name: string; current: boolean; patternId?: string; patternName?: string; clockCode?: string }
export interface RosterDay { id: string; employeeId: string; employeeName: string; date: string; shiftId?: string; shiftName: string }
export interface Punch { id: string; at: string; enteredBy?: string }
export interface TimesheetDay {
  id: string; employeeId: string; employeeNumber: string; employeeName: string; date: string; shiftName?: string; status: string; firstIn?: string; lastOut?: string;
  normalHours: number; overtimeHours: number; premiumHours: number; lateMinutes: number; note?: string; isManual: boolean; isApproved: boolean; approvedBy?: string; runId?: string;
}
export interface ClockImport { imported: boolean; punches: number; alreadyThere: number; unknownCodes: string[]; from?: string; to?: string; errors: { row: number; column: string; message: string }[] }
export interface SendRow { employeeId: string; employeeNumber: string; employeeName: string; overtimeHours: number; premiumHours: number; replaces: number; problem?: string }
export interface SendResult { applied: boolean; rows: SendRow[]; unapproved: number }

export const WEEK = ['Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday', 'Sunday'];

/** A date as the date inputs write it, a number of days from today. */
export const daysFromNow = (days: number) => {
  const d = new Date();
  d.setDate(d.getDate() + days);
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
};
export const weekday = (date: string) => new Date(date + 'T00:00:00').toLocaleDateString(undefined, { weekday: 'short' });
/** The time of a clocking; marked when it falls on the day after. */
export const clock = (at: string | undefined, date: string) => !at ? '' : at.slice(11, 16) + (at.slice(0, 10) > date ? ' (+1)' : '');
