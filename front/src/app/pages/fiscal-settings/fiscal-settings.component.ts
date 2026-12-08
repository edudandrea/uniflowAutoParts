import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { FiscalCertificateStatus, FiscalTaxSettings, FiscalEnvironment } from '../../core/fiscal-certificate.service';
import { EmitenteFiscalData } from '../../core/app-models';
import { ApiService } from '../../core/api.service';
import { AppIconComponent } from '../../shared/app-icon/app-icon.component';

@Component({
  selector: 'app-fiscal-settings',
  imports: [FormsModule, AppIconComponent],
  templateUrl: './fiscal-settings.component.html',
  styleUrl: './fiscal-settings.component.scss',
})
export class FiscalSettingsComponent {
  private readonly api = inject(ApiService);
  protected readonly message = signal('');
  protected readonly busy = signal(false);
  protected readonly certificateLoaded = signal(false);
  protected readonly savedName = signal('');
  protected readonly activeTab = signal<'all' | 'certificate' | 'tax'>('all');
  protected readonly showUpload = signal(false);
  protected readonly validUntil = signal('');
  protected password = '';
  protected file: File | null = null;
  protected fileInput: HTMLInputElement | null = null;
  protected tax: FiscalTaxSettings = { regime: '', icmsCode: '', pisCode: '', cofinsCode: '', icmsRate: null, pisRate: null, cofinsRate: null };
  protected readonly taxMessage = signal('');
  protected readonly taxBusy = signal(false);
  protected readonly taxLoaded = signal(false);

  protected readonly environmentChoice = signal<FiscalEnvironment>('homologacao');
  protected readonly savedEnvironment = signal<FiscalEnvironment | null>(null);
  protected readonly environmentBusy = signal(false);
  protected readonly environmentMessage = signal('');

  protected loadEnvironment(): void {
    if (this.environmentBusy()) return;
    this.environmentBusy.set(true);
    this.environmentMessage.set('');
    this.api.carregarAmbienteFiscal().subscribe({
      next: settings => {
        this.savedEnvironment.set(settings.environment);
        this.environmentChoice.set(settings.environment);
        this.environmentBusy.set(false);
      },
      error: () => {
        this.environmentBusy.set(false);
        this.environmentMessage.set('Não foi possível carregar o ambiente fiscal da empresa. Tente novamente.');
      },
    });
  }

  protected saveEnvironment(): void {
    if (this.environmentBusy() || !this.savedEnvironment() || this.environmentChoice() === this.savedEnvironment()) return;
    this.environmentBusy.set(true);
    this.environmentMessage.set('');
    this.api.salvarAmbienteFiscal(this.environmentChoice()).subscribe({
      next: settings => {
        this.savedEnvironment.set(settings.environment);
        this.environmentChoice.set(settings.environment);
        this.environmentBusy.set(false);
        this.environmentMessage.set('Ambiente fiscal salvo no banco de dados da empresa.');
        this.loadIssuer();
      },
      error: () => {
        this.environmentBusy.set(false);
        this.environmentMessage.set('Não foi possível salvar o ambiente fiscal. A configuração anterior continua em uso.');
      },
    });
  }

  protected environmentLabel(environment: FiscalEnvironment | null): string {
    return environment === 'producao' ? 'Produção' : environment === 'homologacao' ? 'Homologação · sem valor fiscal' : 'Ambiente não carregado';
  }
  protected issuer: EmitenteFiscalData = { razaoSocial: '', inscricaoEstadual: '', logradouro: '', numero: '', complemento: '', bairro: '', municipio: '', codigoMunicipio: '', uf: 'RS', cep: '', serie: 1, proximoNumero: 1 };
  protected readonly issuerBusy = signal(false);
  protected readonly issuerLoaded = signal(false);
  protected readonly issuerMessage = signal('');
  protected loadIssuer(): void {
    this.issuerBusy.set(true); this.issuerMessage.set('');
    this.api.carregarEmitenteFiscal().subscribe({
      next: result => { this.issuer = { ...result.dados, cnpj: result.cnpj }; this.issuerLoaded.set(true); this.issuerBusy.set(false); },
      error: () => { this.issuerLoaded.set(false); this.issuerBusy.set(false); this.issuerMessage.set('Não foi possível carregar os dados do emitente.'); },
    });
  }
  protected saveIssuer(): void {
    if (this.issuerBusy() || !this.issuerLoaded()) return;
    this.issuerBusy.set(true); this.issuerMessage.set('');
    this.api.salvarEmitenteFiscal({ ...this.issuer }).subscribe({
      next: result => { this.issuer = { ...result.dados, cnpj: result.cnpj }; this.issuerBusy.set(false); this.issuerMessage.set('Emitente e numeração fiscal salvos para este ambiente e série.'); },
      error: error => { this.issuerBusy.set(false); this.issuerMessage.set(typeof error.error === 'string' ? error.error : error.error?.detail ?? 'Não foi possível salvar o emitente.'); },
    });
  }
  constructor() {
    this.loadCertificate();
    this.loadTax(false);
    this.loadEnvironment();
    this.loadIssuer();
  }

  protected loadCertificate(): void {
    if (this.busy()) return;
    this.busy.set(true);
    this.message.set('');
    this.api.carregarCertificado().subscribe({
      next: certificate => {
        this.applyCertificate(certificate);
        this.certificateLoaded.set(true);
        this.busy.set(false);
      },
      error: () => {
        this.message.set('Não foi possível consultar o certificado salvo.');
        this.busy.set(false);
      },
    });
  }

  private applyCertificate(certificate: FiscalCertificateStatus | null): void {
    this.savedName.set(certificate?.nomeArquivo ?? '');
    this.validUntil.set(certificate?.validade ?? '');
    this.showUpload.set(!certificate);
    this.password = '';
    this.file = null;
    if (this.fileInput) this.fileInput.value = '';
  }

  protected restoreTax(): void {
    this.loadTax(true);
  }

  private loadTax(restoring: boolean): void {
    if (this.taxBusy()) return;
    this.taxBusy.set(true);
    this.taxMessage.set('');
    this.api.carregarTributacao().subscribe({
      next: settings => {
        this.tax = settings ?? { regime: '', icmsCode: '', pisCode: '', cofinsCode: '', icmsRate: null, pisRate: null, cofinsRate: null };
        this.taxLoaded.set(true);
        this.taxBusy.set(false);
        if (restoring) this.taxMessage.set('Última configuração salva da empresa restaurada.');
      },
      error: () => {
        this.taxBusy.set(false);
        this.taxMessage.set('Não foi possível carregar a configuração da empresa. Clique em Restaurar configuração salva para tentar novamente.');
      },
    });
  }

  protected certificateStatus(): string {
    if (!this.certificateLoaded()) return this.busy() ? 'Consultando certificado' : 'Status indisponível';
    if (!this.savedName()) return 'Não configurado';
    if (!this.validUntil()) return 'Certificado cadastrado';
    return new Date(this.validUntil()).getTime() > Date.now() ? 'Configurado e válido' : 'Certificado vencido';
  }

  protected certificateExpiry(): string {
    return this.validUntil() ? new Date(this.validUntil()).toLocaleDateString('pt-BR') : 'Valide novamente para consultar';
  }

  protected saveTax(): void {
    if (this.taxBusy() || !this.taxLoaded()) return;
    const simple = this.tax.regime === '1' || this.tax.regime === '4';
    const codes = simple ? ['101', '102', '103', '201', '202', '203', '300', '400', '500', '900'] : ['00', '02', '10', '15', '20', '30', '40', '41', '50', '51', '53', '60', '61', '70', '90'];
    if (!['1', '2', '3', '4'].includes(this.tax.regime) || !codes.includes(this.tax.icmsCode) || !/^(0[1-9]|49|5[0-6]|6[0-7]|7[0-5]|98|99)$/.test(this.tax.pisCode) || !/^(0[1-9]|49|5[0-6]|6[0-7]|7[0-5]|98|99)$/.test(this.tax.cofinsCode)) {
      this.taxMessage.set('Selecione o regime e informe os códigos fiscais válidos, conforme orientação do contador.'); return;
    }
    const rates = [this.tax.icmsRate, this.tax.pisRate, this.tax.cofinsRate, this.tax.aliquotaEfetivaIbsSimples, this.tax.aliquotaEfetivaCbsSimples, this.tax.aliquotaCbsRegular];
    if (rates.some(rate => rate != null && (!Number.isFinite(rate) || rate < 0 || rate > 100))) {
      this.taxMessage.set('As alíquotas devem estar entre 0 e 100%.'); return;
    }
    this.taxBusy.set(true);
    this.taxMessage.set('');
    this.api.salvarTributacao({ ...this.tax }).subscribe({
      next: settings => {
        this.tax = settings;
        this.taxBusy.set(false);
        this.taxMessage.set('Configuração tributária salva no banco de dados da empresa.');
      },
      error: () => {
        this.taxBusy.set(false);
        this.taxMessage.set('Não foi possível salvar a configuração tributária. Tente novamente.');
      },
    });
  }

  protected selectFile(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.fileInput = input;
    this.file = input.files?.[0] ?? null;
    this.message.set('');
  }

  protected save(): void {
    if (this.busy() || !this.certificateLoaded()) return;
    const file = this.file;
    if (!file || !/\.(pfx|p12)$/i.test(file.name) || file.size > 1_000_000 || file.size === 0) {
      this.message.set('Selecione um certificado A1 .pfx ou .p12 de até 1 MB.'); return;
    }
    if (!this.password) { this.message.set('Informe a senha do certificado.'); return; }
    this.busy.set(true); this.message.set('');
    this.api.salvarCertificado(file, this.password).subscribe({
      next: result => {
        this.applyCertificate(result);
        this.message.set(`Certificado salvo. Válido até ${this.certificateExpiry()}.`);
        this.busy.set(false);
      },
      error: error => { this.message.set(typeof error.error === 'string' ? error.error : error.error?.detail ?? 'Não foi possível salvar o certificado.'); this.busy.set(false); },
    });
  }

  protected remove(): void {
    if (this.busy() || !this.savedName()) return;
    this.busy.set(true);
    this.api.removerCertificado().subscribe({
      next: () => { this.applyCertificate(null); this.message.set('Certificado removido.'); this.busy.set(false); },
      error: () => { this.message.set('Não foi possível remover o certificado.'); this.busy.set(false); },
    });
  }

  protected testConnection(): void {
    if (this.busy() || this.environmentBusy() || !this.savedEnvironment() || this.environmentChoice() !== this.savedEnvironment()) return;
    this.busy.set(true);
    this.api.consultarStatusSefaz().subscribe({
      next: result => { this.message.set(`SEFAZ/RS · ${this.environmentLabel(result.ambiente)}: ${result.codigo} — ${result.motivo}. Esta consulta não emite nota fiscal.`); this.busy.set(false); },
      error: error => { this.message.set(error.error?.detail ?? 'Não foi possível consultar a SEFAZ/RS.'); this.busy.set(false); },
    });
  }
}
