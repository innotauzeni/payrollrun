import { Branch } from './models';

export interface CompanySettings {
  taxNumber?: string; nssaNumber?: string; zimdefNumber?: string; necNumber?: string;
  apwcsPercent: number; exemptFromZimdef: boolean; exemptFromStandardsLevy: boolean;
}
export interface Lookup { id: string; code: string; name: string; isActive: boolean }
export interface Currency { id: string; code: string; name: string; isBase: boolean; isActive: boolean }
export interface ExchangeRate { id: string; currencyCode: string; effectiveDate: string; rate: number }
export const FREQUENCIES = ['Monthly', 'Fortnightly', 'Weekly', 'Daily'] as const;
export interface PayGroup { id: string; code: string; name: string; frequency: string; anchorDate?: string; isActive: boolean }
export interface PayPeriod { id: string; year: number; number: number; startDate: string; endDate: string; payDate: string; status: string }

export const CODE_TYPES = ['Earning', 'Deduction', 'Benefit', 'EmployerContribution'] as const;
export const CALC_METHODS = ['FixedAmount', 'PercentOfBasic', 'RateTimesUnits'] as const;
export interface TransactionCode {
  id: string; code: string; name: string; type: string; method: string; taxable: boolean; pensionable: boolean; nssaApplicable: boolean;
  levyApplicable: boolean; prorated: boolean; glAccount?: string; isSystem: boolean; isActive: boolean; taxTreatment: string;
}

export const TREATMENTS = ['Normal', 'Bonus', 'PensionContribution', 'MedicalContribution'] as const;

export interface TaxBand { upper: number | null; rate: number; deduct: number }
export interface TaxTable { currency: string; frequency: string; bands: TaxBand[] }
export interface RuleSet {
  id: string; name: string; effectiveFrom: string; source: string; isApproved: boolean; approvedBy?: string; approvedAt?: string;
  rules: { taxTables: TaxTable[] } & Record<string, unknown>;
}
export interface PayLine { code: string; name: string; type: string; currency: string; amount: number }
export interface CurrencyTotal { currency: string; earnings: number; benefits: number; taxableIncome: number; deductions: number; netPay: number; employerCost: number }
export interface Calculation {
  result: { lines: PayLine[]; totals: CurrencyTotal[]; trace: string[]; warnings: string[] };
  ruleSetName: string; rulesApproved: boolean; period: string; payDate: string; rates: Record<string, number>;
}

export const GENDERS = ['Unspecified', 'Female', 'Male'] as const;
export const MARITAL = ['Unspecified', 'Single', 'Married', 'Divorced', 'Widowed'] as const;
export const EMPLOYMENT = ['Permanent', 'Contract', 'Casual', 'Intern'] as const;

export interface EmployeeListItem {
  id: string; employeeNumber: string; firstName: string; surname: string; payGroupId: string; payGroup: string;
  department?: string; jobTitle?: string; hireDate: string; terminationDate?: string;
}
export interface EmployeeData {
  employeeNumber: string; title: string | null; firstName: string; middleName: string | null; surname: string; nationalId: string | null;
  gender: string; dateOfBirth: string | null; maritalStatus: string; email: string | null; phone: string | null; address: string | null;
  taxNumber: string | null; nssaNumber: string | null; isDisabled: boolean; isBlind: boolean; payGroupId: string; branchId: string | null;
  departmentId: string | null; costCentreId: string | null; gradeId: string | null; jobTitleId: string | null; labourBodyId: string | null;
  employmentType: string; hireDate: string; contractEndDate: string | null; terminationDate: string | null; terminationReason: string | null;
}
export interface Employee { id: string; data: EmployeeData }
export interface EmployeeOptions {
  payGroups: PayGroup[]; branches: Branch[]; departments: Lookup[]; costCentres: Lookup[]; grades: Lookup[]; jobTitles: Lookup[];
  labourBodies: Lookup[]; banks: Lookup[]; currencies: Currency[]; transactionCodes: TransactionCode[];
}
export interface BankAccount {
  method: string; currency: string; bankId: string | null; branchCode: string | null; accountName: string | null; accountNumber: string | null;
  splitType: string; splitValue: number;
}
export interface Dependant { name: string; relationship: string; dateOfBirth: string | null }
export interface RecurringItem {
  id: string; transactionCodeId: string; code: string; name: string; type: string; method: string; currency: string;
  amount?: number; rate?: number; startDate: string; endDate?: string;
}
export interface EmployeeChange { field: string; oldValue?: string; newValue?: string; userName?: string; createdAt: string }
export interface ImportError { sheet: string; row: number; column: string; message: string }
export interface ImportResult {
  imported: boolean; employees: number; recurringItems: number; bankAccounts: number; newLookups: string[]; errors: ImportError[];
}

/** "EmployerContribution" reads as "Employer contribution". */
export function words(value: string): string {
  const spaced = value.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase();
  return spaced.charAt(0).toUpperCase() + spaced.slice(1);
}
