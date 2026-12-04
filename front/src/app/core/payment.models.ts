export const paymentTypes = [
  { tipo: 'pix', label: 'Pix' },
  { tipo: 'debito', label: 'Cartão de débito' },
  { tipo: 'credito', label: 'Cartão de crédito' },
  { tipo: 'boleto', label: 'Boleto' },
] as const;

export type PaymentType = typeof paymentTypes[number]['tipo'];

export interface PaymentMethod {
  tipo: PaymentType;
  ativa: boolean;
  chavePix: string | null;
  nomeRecebedor: string | null;
  cidadeRecebedor: string | null;
}

export type C6Product = 'boleto' | 'cartoes';
export type C6Environment = 'homologacao' | 'producao';

export interface C6Configuration {
  ambiente: C6Environment;
  clientId: string;
  configurada: boolean;
}

export interface PixQr {
  payload: string;
  pngBase64: string;
  codigo: string;
}

export interface PixConfirmation {
  pagamentoId: string;
  vendaId: string;
  clienteId: number;
  valor: number;
  codigoQr: string;
}
