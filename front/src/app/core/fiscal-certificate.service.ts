export type FiscalEnvironment = 'homologacao' | 'producao';
export interface FiscalEnvironmentSettings {
  environment: FiscalEnvironment;
  emissaoDisponivel: boolean;
  seriePadrao?: number;
  regime?: string | null;
  rtcSimplesDisponivel?: boolean;
  rtcSimplesObrigatoria?: boolean;
  rtcRegular?: boolean;
  rtcRegularCompoeTotal?: boolean;
  aliquotaCbsRegular?: number | null;
  aliquotaIcms?: number | null;
}

export interface FiscalCertificateStatus {
  nomeArquivo: string;
  validade: string;
}

export interface FiscalTaxSettings {
  regime: string;
  icmsCode: string;
  pisCode: string;
  cofinsCode: string;
  icmsRate: number | null;
  pisRate: number | null;
  cofinsRate: number | null;
  aliquotaEfetivaIbsSimples?: number | null;
  aliquotaEfetivaCbsSimples?: number | null;
  optanteRegimeRegularIbsCbs?: boolean;
  aliquotaCbsRegular?: number | null;
}
