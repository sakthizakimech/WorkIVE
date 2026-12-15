namespace HCM.Domain.Employees;

public enum EmploymentStatus { PreHire = 0, Probation = 1, Active = 2, OnNotice = 3, Suspended = 4, Terminated = 5 }
public enum Gender { Unspecified = 0, Male = 1, Female = 2, Other = 3 }
public enum MaritalStatus { Unspecified = 0, Single = 1, Married = 2, Divorced = 3, Widowed = 4 }
public enum EmploymentType { FullTime = 0, PartTime = 1, Contract = 2, Intern = 3, Consultant = 4 }
public enum ContractType { Unlimited = 0, Limited = 1, Probationary = 2, Fixed = 3 }
public enum TerminationType { Resignation = 0, Termination = 1, EndOfContract = 2, Retirement = 3, Death = 4, Absconding = 5, Redundancy = 6 }
public enum DependentRelation { Spouse = 0, Child = 1, Parent = 2, Sibling = 3, Other = 4 }
public enum ChecklistKind { Onboarding = 0, Offboarding = 1 }
public enum JobChangeReason { Hire = 0, Transfer = 1, Promotion = 2, Demotion = 3, Reorganization = 4, Correction = 5 }
public enum SalaryChangeReason { Hire = 0, Increment = 1, Promotion = 2, Adjustment = 3, Correction = 4, Demotion = 5 }
