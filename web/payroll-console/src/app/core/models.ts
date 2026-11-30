export interface MenuItem { id: number; name: string; route: string }
export interface MenuModule { name: string; icon: string; items: MenuItem[] }
export interface MenuSection { name: string; modules: MenuModule[] }
export interface Me {
  id: string; email: string; name: string; surname: string; clientId: string | null; clientName: string | null; companies?: { id: string; name: string }[];
  mustChangePassword: boolean; roles: string[]; permissions: string[]; menus: MenuSection[];
  userName: string; phone?: string; lastLoginAt?: string; createdAt: string;
}
export interface AuthResult { accessToken: string; refreshToken: string; expiresAt: string; user: Me }
export interface Company { id: string; name: string; tradingName?: string; email?: string; phone?: string; address?: string; isActive: boolean; createdAt: string }
export interface User {
  id: string; email: string; name: string; surname: string; clientId: string | null; clientName: string | null; companies?: { id: string; name: string }[];
  isActive: boolean; mustChangePassword: boolean; lastLoginAt: string | null; roles: string[];
  userName: string; phone?: string; createdAt: string;
}
export interface Role { id: string; name: string; level: string; description?: string; isSystem: boolean }
export interface Permission { id: number; name: string; displayName: string; module: string }
export interface Catalogue { permissions: Permission[]; menus: MenuSection[] }
export interface RoleAccess { role: Role; permissionIds: number[]; submoduleIds: number[] }
export interface Branch { id: string; clientId: string; code: string; name: string; address?: string; phone?: string; isActive: boolean }
export interface AuditEntry { id: number; clientId: string | null; userName?: string; action: string; details?: string; ipAddress?: string; createdAt: string }
export interface Paged<T> { items: T[]; total: number; page: number; pageSize: number }
export interface Dashboard {
  companies?: number; users: number; branches: number; employees?: number; newThisMonth?: number; leavingThisMonth?: number;
  byDepartment?: { name: string; count: number }[];
  upcoming?: { payGroup: string; year: number; number: number; payDate: string; hasRun: boolean }[];
  payByMonth?: { year: number; month: number; currency: string; netPay: number; employerCost: number; employees: number }[];
  openRuns?: { id: string; payGroup: string; year: number; number: number; status: string }[];
  toDo?: string[];
}
