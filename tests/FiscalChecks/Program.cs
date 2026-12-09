using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Xml;
using System.Xml.Linq;
using back.Contracts;
using back.Models;
using back.Services;

var checks = 0;
void Check(bool value, string message)
{
    if (!value) throw new Exception(message);
    checks++;
}
void Reject(Action action, string message)
{
    try { action(); }
    catch (Exception e) when (e is ArgumentException or XmlException) { checks++; return; }
    throw new Exception(message);
}

// Somente fixtures locais; nenhuma chamada externa ou transmissao fiscal.
const string cnpj = "12345678000195";
const string chave = "43261112345678000195550010000000011123456780";
var ns = NotaFiscalXml.Ns;
var xml = $"""
<nfeProc versao="4.00" xmlns="{ns}"><NFe><infNFe Id="NFe{chave}" versao="4.00"><ide><mod>55</mod><tpNF>1</tpNF><nNF>1</nNF><serie>1</serie><dhEmi>2026-11-06T09:00:00-03:00</dhEmi><tpAmb>2</tpAmb></ide><emit><CNPJ>{cnpj}</CNPJ></emit><dest><xNome>Cliente de teste</xNome><CPF>12345678909</CPF></dest><total><ICMSTot><vNF>125.50</vNF></ICMSTot></total></infNFe></NFe><protNFe><infProt><tpAmb>2</tpAmb><chNFe>{chave}</chNFe><cStat>100</cStat><nProt>143260000000001</nProt></infProt></protNFe></nfeProc>
""";
var nota = NotaFiscalXml.Importar(xml, 1, "12.345.678/0001-95");
Check(nota.EmpresaId == 1 && nota.Valor == 125.50m && nota.Tipo == "NFe", "Importacao perdeu dados fiscais.");
Check(nota.Emissao == new DateTime(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc), "Fuso horario incorreto.");
Check(nota.Xml == xml && nota.Pdf is null, "O XML original deve ser preservado e o PDF nao deve ser inventado.");
Reject(() => NotaFiscalXml.Importar(xml, 2, "00000000000000"), "Aceitou nota de outra empresa.");
Reject(() => NotaFiscalXml.Importar(xml.Replace("<tpNF>1", "<tpNF>0"), 1, cnpj), "Aceitou nota de entrada.");
Reject(() => NotaFiscalXml.Importar(xml.Replace("<cStat>100", "<cStat>301"), 1, cnpj), "Aceitou protocolo sem autorizacao.");
Reject(() => NotaFiscalXml.Ler("<!DOCTYPE x [<!ENTITY a SYSTEM 'file:///etc/passwd'>]><x>&a;</x>"), "Aceitou entidade externa.");

using var rsa = RSA.Create(2048);
var request = new CertificateRequest("CN=Fiscal checks:" + cnpj, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
var cancelXml = SefazEventosService.CriarEvento(nota, "110111", 1, "Cancelamento solicitado pelo cliente", cert);
var doc = new XmlDocument { PreserveWhitespace = true };
doc.LoadXml(cancelXml);
var signature = (XmlElement)doc.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl)[0]!;
var signed = new SignedXml(doc);
signed.LoadXml(signature);
Check(signed.CheckSignature(cert, true), "Assinatura do cancelamento invalida apos serializacao.");
var cancel = XDocument.Parse(cancelXml);
Check(cancel.Descendants(ns + "nProt").Single().Value == nota.Protocolo, "Cancelamento sem protocolo da nota.");
Check(cancel.Descendants(ns + "infEvento").Single().Attribute("Id")!.Value == "ID110111" + chave + "01", "ID do evento incorreto.");
var correcaoXml = SefazEventosService.CriarEvento(nota, "110110", 2, "Corrigir observacao para entrega no portao dois.", cert);
doc.LoadXml(correcaoXml);
signed = new SignedXml(doc);
signed.LoadXml((XmlElement)doc.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl)[0]!);
Check(signed.CheckSignature(cert, true), "Assinatura da carta de correcao invalida.");
Check(XDocument.Parse(correcaoXml).Descendants(ns + "nSeqEvento").Single().Value == "2", "Sequencia da CC-e incorreta.");
Reject(() => SefazEventosService.CriarEvento(nota, "110110", 21, "Correcao acima do limite de eventos.", cert), "Permitiu mais de 20 correcoes.");
Reject(() => SefazEventosService.CriarEvento(nota, "110111", 1, "Curto", cert), "Permitiu justificativa curta.");
nota.Tipo = "NFCe";
Reject(() => SefazEventosService.CriarEvento(nota, "110110", 1, "Correcao de uma NFC-e nao pode existir.", cert), "Permitiu carta de correcao em NFC-e.");
nota.Tipo = "NFe";
nota.Ambiente = 1;
Check(XDocument.Parse(SefazEventosService.CriarEvento(nota, "110111", 1, "Cancelamento de nota de producao.", cert)).Descendants(ns + "tpAmb").Single().Value == "1", "Evento de producao usou ambiente de homologacao.");
nota.Ambiente = 2;

string Retorno(string codigo, string protocolo = "143260000000002") => $"""
<retEnvEvento xmlns="{ns}"><cStat>128</cStat><retEvento><infEvento><tpAmb>2</tpAmb><chNFe>{chave}</chNFe><tpEvento>110111</tpEvento><nSeqEvento>1</nSeqEvento><cStat>{codigo}</cStat><xMotivo>Resultado de teste</xMotivo><nProt>{protocolo}</nProt></infEvento></retEvento></retEnvEvento>
""";
Check(SefazEventosService.LerRetorno(Retorno("135"), nota, "110111", 1).Confirmado, "Nao reconheceu confirmacao.");
Check(!SefazEventosService.LerRetorno(Retorno("128"), nota, "110111", 1).Confirmado, "Lote processado nao confirma evento.");
Check(!SefazEventosService.LerRetorno(Retorno("135", ""), nota, "110111", 1).Confirmado, "Aceitou confirmacao sem protocolo.");
Check(!SefazEventosService.LerRetorno(Retorno("573"), nota, "110111", 1).Confirmado, "Duplicidade nao confirma processamento local.");
Check(!SefazEventosService.LerRetorno(Retorno("136"), nota, "110111", 1).Confirmado, "Evento nao vinculado nao confirma cancelamento.");
var rejeitado = SefazEventosService.LerRetorno($"<retEnvEvento xmlns=\"{ns}\"><cStat>215</cStat><xMotivo>Falha no schema</xMotivo></retEnvEvento>", nota, "110111", 1);
Check(rejeitado.Codigo == "215" && !rejeitado.Confirmado, "Rejeicao de lote deve ser registrada sem simular confirmacao.");
Reject(() => SefazEventosService.LerRetorno(Retorno("135"), nota, "110110", 1), "Aceitou retorno de outro tipo de evento.");
Reject(() => SefazEventosService.LerRetorno(Retorno("135"), nota, "110111", 2), "Aceitou retorno de outra sequencia.");
Reject(() => SefazEventosService.LerRetorno(Retorno("135").Replace("<tpAmb>2", "<tpAmb>1"), nota, "110111", 1), "Aceitou retorno de outro ambiente.");
foreach (var (environment, codigo, host) in new[] { ("producao", 1, "nfe.sefazrs.rs.gov.br"), ("homologacao", 2, "nfe-homologacao.sefazrs.rs.gov.br") })
{
    Check(SefazAmbientes.Codigo(environment) == codigo && SefazAmbientes.Nome(codigo) == environment, "Codigo de ambiente incorreto.");
    Check(new Uri(SefazAmbientes.UrlStatus(codigo)).Host == host, "Consulta de status foi roteada para o ambiente incorreto.");
    Check(XDocument.Parse(SefazAmbientes.EnvelopeStatus(codigo)).Descendants(ns + "tpAmb").Single().Value == codigo.ToString(), "Envelope da SEFAZ usa outro ambiente.");
}
Reject(() => SefazAmbientes.UrlStatus(3), "Aceitou ambiente desconhecido para a SEFAZ.");
Reject(() => SefazAmbientes.Codigo("https://invalid.test"), "Aceitou endereco arbitrario como ambiente.");
using var emissionCertificate = NfeFixtures.Certificate();
var generated = NfeGerador.Criar(NfeFixtures.Empresa(), NfeFixtures.Config(), NfeFixtures.Tax(), NfeFixtures.Cliente(),
    new Dictionary<int, CadastroItens> { [1] = NfeFixtures.Produto() }, NfeFixtures.Request(), 1, 1, emissionCertificate);
Check(generated.Valor == 40 && generated.Situacao == "Processando", "Nota foi autorizada sem retorno da SEFAZ.");
var generatedDocument = new XmlDocument { PreserveWhitespace = true }; generatedDocument.LoadXml(generated.XmlEnvioNfe);
var generatedSignature = new SignedXml(generatedDocument); generatedSignature.LoadXml((XmlElement)generatedDocument.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl)[0]!);
Check(generatedSignature.CheckSignature(emissionCertificate, true), "Assinatura da NF-e invalida.");
var authorization = NfeFixtures.Autorizacao(XElement.Parse(generated.XmlEnvioNfe));
NfeAutorizacaoService.AplicarRetorno(generated, authorization);
Check(generated.Situacao == "Autorizada" && generated.Protocolo.Length == 15 && XDocument.Parse(generated.Xml).Root!.Name.LocalName == "nfeProc", "Autorizacao nao gerou XML protocolado.");
generatedDocument.LoadXml(generated.Xml);
var signedNfe = generatedDocument.GetElementsByTagName("NFe", ns.NamespaceName)[0]!;
var verificationDoc = new XmlDocument { PreserveWhitespace = true }; verificationDoc.LoadXml(signedNfe.OuterXml);
var verificationSignature = new SignedXml(verificationDoc); verificationSignature.LoadXml((XmlElement)verificationDoc.GetElementsByTagName("Signature", SignedXml.XmlDsigNamespaceUrl)[0]!);
Check(verificationSignature.CheckSignature(emissionCertificate, true), "XML protocolado perdeu a assinatura da NF-e.");
Reject(() => NfeAutorizacaoService.AplicarRetorno(generated, NfeFixtures.Autorizacao(XElement.Parse(generated.XmlEnvioNfe), ambiente: 2)), "Aceitou autorizacao de outro ambiente.");
var badDigest = NfeFixtures.Autorizacao(XElement.Parse(generated.XmlEnvioNfe)); badDigest.Descendants(ns + "digVal").Single().Value = "incorreto";
Reject(() => NfeAutorizacaoService.AplicarRetorno(generated, badDigest), "Aceitou protocolo de outro XML.");
using var otherCertificate = NfeFixtures.Certificate("98765432000199");
Reject(() => NfeAssinatura.ValidarTitular(otherCertificate, cnpj), "Aceitou certificado de outro emitente.");
Check(SefazAmbientes.UrlServico("NFeAutorizacao4", 1).Contains("https://nfe.sefazrs.rs.gov.br/"), "Autorizacao de producao roteada incorretamente.");
Check(SefazAmbientes.UrlServico("NFeRecepcaoEvento4", 2).Contains("nfe-homologacao"), "Evento de teste roteado para producao.");
var discountItems = Enumerable.Range(1, 4).ToDictionary(i => i, i => NfeFixtures.Produto(i));
discountItems[1].Codfabricante = 98765;
var splitRequest = NfeFixtures.Request() with { Itens = Enumerable.Range(1, 4).Select(i => new back.Contracts.EmitirNfeItemRequest(i, 1, 1, 0)).ToArray(), Desconto = 0.02m, Pagamentos = [new("Pix", 3.98m)] };
var splitNote = NfeGerador.Criar(NfeFixtures.Empresa(), NfeFixtures.Config(), NfeFixtures.Tax(), NfeFixtures.Cliente(), discountItems, splitRequest, 2, 1, emissionCertificate);
Check(splitNote.Valor == 3.98m && XDocument.Parse(splitNote.Xml).Descendants(ns + "prod").Sum(p => decimal.Parse(p.Element(ns + "vDesc")?.Value ?? "0", System.Globalization.CultureInfo.InvariantCulture)) == 0.02m, "Rateio perdeu centavos ou gerou valores negativos.");
var codigosFabricante = XDocument.Parse(splitNote.Xml).Descendants(ns + "infAdProd").ToArray();
Check(codigosFabricante.Length == 1 && codigosFabricante[0].Value == "Código do fabricante: 98765" &&
    codigosFabricante[0].Parent?.Attribute("nItem")?.Value == "1",
    "Codigo numerico do fabricante foi omitido ou associado ao item incorreto.");
Reject(() => NfeGerador.Criar(NfeFixtures.Empresa(), NfeFixtures.Config(), NfeFixtures.Tax(), NfeFixtures.Cliente(), new Dictionary<int,CadastroItens> { [1] = NfeFixtures.Produto() }, NfeFixtures.Request() with { Modelo = "65" }, 3, 1, emissionCertificate), "Emitiu NFC-e sem CSC e leiaute especifico.");
// CPF and CNPJ recipients must generate the correct XML without changing company tax settings.
foreach (var documento in new[] { "12345678909", "98765432000199" })
{
    var customer = NfeFixtures.Cliente(); customer.CpfCnpj = documento;
    customer.IndicadorIe = IndicadorIe.NaoContribuinte; customer.ConsumidorFinal = true; customer.InscricaoEstadual = null;
    var tax = NfeFixtures.Tax();
    var sale = NfeFixtures.Request() with { Csosn = "102" };
    var note = NfeGerador.Criar(NfeFixtures.Empresa(), NfeFixtures.Config(), tax, customer,
        new Dictionary<int, CadastroItens> { [1] = NfeFixtures.Produto() }, sale, 4, 1, emissionCertificate);
    var fiscalXml = XDocument.Parse(note.XmlEnvioNfe);
    var dest = fiscalXml.Descendants(ns + "dest").Single();
    Check(dest.Element(ns + (documento.Length == 11 ? "CPF" : "CNPJ"))?.Value == documento, "Documento incorreto no XML.");
    Check(dest.Element(ns + "indIEDest")?.Value == "9" && dest.Element(ns + "IE") is null, "Nao contribuinte recebeu IE.");
    Check(fiscalXml.Descendants(ns + "indFinal").Single().Value == "1", "Consumidor final incorreto.");
    Check(fiscalXml.Descendants(ns + "ICMSSN102").Any() && !fiscalXml.Descendants(ns + "pCredSN").Any(), "102 gerou credito indevido.");
    Check(tax.IcmsCode == "101", "Escolha da venda alterou tributacao da empresa.");
    Reject(() => NfeGerador.Criar(NfeFixtures.Empresa(), NfeFixtures.Config(), tax, customer,
        new Dictionary<int, CadastroItens> { [1] = NfeFixtures.Produto() }, sale with { Csosn = "101" }, 5, 1, emissionCertificate), "Permitiu credito para nao contribuinte.");
}
var invalidCsosn = NfeFixtures.Request() with { Csosn = "999" };
Reject(() => NfeGerador.Criar(NfeFixtures.Empresa(), NfeFixtures.Config(), NfeFixtures.Tax(), NfeFixtures.Cliente(),
    new Dictionary<int, CadastroItens> { [1] = NfeFixtures.Produto() }, invalidCsosn, 6, 1, emissionCertificate), "Aceitou CSOSN invalido.");

// Exercise the actual signed XML without a CFOP from the caller.
var autoRequest = NfeFixtures.Request() with { Cfop = null, Csosn = "102" };
var autoProducts = new Dictionary<int, CadastroItens> { [1] = NfeFixtures.Produto() };
XDocument ClassificarVenda(Cliente cliente, ConfiguracaoTributaria tax, back.Contracts.EmitirNfeRequest request) =>
    XDocument.Parse(NfeGerador.Criar(NfeFixtures.Empresa(), NfeFixtures.Config(), tax, cliente,
        autoProducts, request, 7, 1, emissionCertificate).XmlEnvioNfe);
void VerificarOperacao(XDocument xml, string cfop, string destino)
{
    Check(xml.Descendants(ns + "CFOP").Single().Value == cfop, $"CFOP automático deveria ser {cfop}.");
    Check(xml.Descendants(ns + "idDest").Single().Value == destino, $"idDest deveria ser {destino}.");
}

var fiscalCustomer = NfeFixtures.Cliente();
var standardTax = NfeFixtures.Tax();
VerificarOperacao(ClassificarVenda(fiscalCustomer, standardTax, autoRequest), "5102", "1");
fiscalCustomer.CadastroEndereco!.Uf = " sc ";
fiscalCustomer.CadastroEndereco.Municipio = "Florianópolis";
fiscalCustomer.CadastroEndereco.CodigoIbgeMunicipio = "4205407";
var interstate = ClassificarVenda(fiscalCustomer, standardTax, autoRequest);
VerificarOperacao(interstate, "6102", "2");
Check(interstate.Descendants(ns + "enderDest").Single().Element(ns + "UF")!.Value == "SC", "UF fiscal não foi normalizada.");
fiscalCustomer.IndicadorIe = IndicadorIe.ContribuinteIsento;
VerificarOperacao(ClassificarVenda(fiscalCustomer, standardTax, autoRequest), "6102", "2");
fiscalCustomer.IndicadorIe = IndicadorIe.NaoContribuinte;
Reject(() => ClassificarVenda(fiscalCustomer, standardTax, autoRequest), "Aceitou revenda interestadual a não contribuinte sem consumidor final.");
fiscalCustomer.CpfCnpj = "12345678909";
fiscalCustomer.ConsumidorFinal = true;
VerificarOperacao(ClassificarVenda(fiscalCustomer, standardTax, autoRequest), "6108", "2");
VerificarOperacao(ClassificarVenda(fiscalCustomer, standardTax, autoRequest with { RetiradaNoEstabelecimento = true }), "5102", "1");
Reject(() => ClassificarVenda(fiscalCustomer, standardTax, autoRequest with { RetiradaNoEstabelecimento = true, IndicadorPresenca = 2 }), "Aceitou retirada não presencial.");
Reject(() => ClassificarVenda(fiscalCustomer, standardTax, autoRequest with { Cfop = "5405" }), "Aceitou CFOP legado incompatível.");
standardTax.Regime = "4";
VerificarOperacao(ClassificarVenda(fiscalCustomer, standardTax, autoRequest), "6102", "2");
fiscalCustomer.CadastroEndereco.CodigoIbgeMunicipio = "4314902";
Reject(() => ClassificarVenda(fiscalCustomer, standardTax, autoRequest), "Aceitou código IBGE de outra UF.");
var itemLegado = NfeFixtures.Request().Itens.Single();
var serializadoLegado = System.Text.Json.JsonSerializer.Serialize(new
{
    itemLegado.ProdutoId, itemLegado.Quantidade, itemLegado.PrecoUnitario,
    itemLegado.DescontoPercentual, itemLegado.Origem, itemLegado.Ncm, itemLegado.Unidade
});
Check(System.Text.Json.JsonSerializer.Serialize(itemLegado) == serializadoLegado, "O hash de tentativas anteriores deve permanecer recuperável.");
Check(System.Text.Json.JsonSerializer.Serialize(itemLegado with { CClassTrib = "000001" }).Contains("\"CClassTrib\":\"000001\""),
    "A classificação informada deve compor o hash de novas tentativas.");

var rtcTax = NfeFixtures.Tax();
rtcTax.AliquotaEfetivaIbsSimples = 0.125m;
rtcTax.AliquotaEfetivaCbsSimples = 1.25m;
var rtcProducts = new Dictionary<int, CadastroItens> { [1] = NfeFixtures.Produto(), [2] = NfeFixtures.Produto(2) };
var rtcRequest = NfeFixtures.Request() with
{
    Itens = [new(1, 2, 20, 10, CClassTrib: "000001"), new(2, 1, 30, 0, CClassTrib: "000001")],
    Desconto = 6,
    Frete = 3,
    Despesas = 1,
    ModalidadeFrete = 0,
    Pagamentos = [new("Pix", 64)]
};
NotaFiscal CriarRtc(EmitirNfeRequest request, ConfiguracaoTributaria tax, DateTimeOffset instante, int ambiente = 1)
{
    var config = NfeFixtures.Config();
    config.Ambiente = ambiente;
    return NfeGerador.Criar(NfeFixtures.Empresa(), config, tax, NfeFixtures.Cliente(),
        rtcProducts, request with { Ambiente = ambiente }, 8, 1, emissionCertificate, new FiscalTestClock(instante));
}

var primeiroDiaObrigatorio = new DateTimeOffset(2027, 3, 1, 3, 0, 0, TimeSpan.Zero);
var rtcNote = CriarRtc(rtcRequest, rtcTax, primeiroDiaObrigatorio);
var rtcXml = XDocument.Parse(rtcNote.XmlEnvioNfe);
var rtcImpostos = rtcXml.Descendants(ns + "IBSCBS").ToArray();
Check(rtcImpostos.Length == 2 && rtcImpostos.All(ibscbs =>
    (string?)ibscbs.Element(ns + "CST") == "000" && (string?)ibscbs.Element(ns + "cClassTrib") == "000001" &&
    ibscbs.Element(ns + "gTribSN") is not null && ibscbs.Element(ns + "gIBSCBS") is null),
    "Os itens devem usar CST 000 e o grupo do Simples Nacional.");
Check(rtcXml.Descendants(ns + "cAtivSN").Select(x => x.Value).SequenceEqual(["01", "01"]), "Código de atividade de revenda incorreto.");
Check(!rtcXml.Descendants(ns + "PIS").Any() && !rtcXml.Descendants(ns + "COFINS").Any(), "A venda em 2027 não destaca PIS e COFINS.");
Check(rtcXml.Descendants(ns + "vItem").Select(x => x.Value).SequenceEqual(["34.92", "29.08"]), "Os valores dos itens devem refletir o rateio da venda.");
var rtcTotais = rtcXml.Descendants(ns + "IBSCBSTot").Single().Element(ns + "gTribSN")!;
Check((string?)rtcTotais.Element(ns + "vIBSSN") == "0.08" && (string?)rtcTotais.Element(ns + "vCBSSN") == "0.80",
    "Total do IBS e da CBS deve somar os valores arredondados por item, já com descontos e encargos.");
Check(rtcNote.Valor == 64 && rtcXml.Descendants(ns + "vNFTot").Single().Value == "64.00" &&
    rtcXml.Descendants(ns + "vPag").Single().Value == "64.00", "IBS/CBS do Simples não devem ser cobrados de novo no total da venda.");

Reject(() => CriarRtc(NfeFixtures.Request(), rtcTax, primeiroDiaObrigatorio), "Aceitou revenda do Simples sem classificação obrigatória.");
Reject(() => CriarRtc(rtcRequest with { Itens = [rtcRequest.Itens[0] with { CClassTrib = "000002" }, rtcRequest.Itens[1]] }, rtcTax, primeiroDiaObrigatorio),
    "Aceitou um código oficial que se aplica à exploração de via em uma revenda de mercadoria.");
Reject(() => CriarRtc(rtcRequest, NfeFixtures.Tax(), primeiroDiaObrigatorio), "Aceitou destaque sem alíquotas efetivas cadastradas.");
Check(!XDocument.Parse(CriarRtc(NfeFixtures.Request(), rtcTax, primeiroDiaObrigatorio.AddSeconds(-1)).XmlEnvioNfe)
    .Descendants(ns + "IBSCBS").Any(), "A obrigatoriedade deve acompanhar a data local da emissão.");
var mei = NfeFixtures.Tax();
mei.Regime = "4";
mei.IcmsCode = "102";
Check(!XDocument.Parse(CriarRtc(NfeFixtures.Request(), mei, primeiroDiaObrigatorio).XmlEnvioNfe)
    .Descendants(ns + "IBSCBS").Any(), "MEI não deve informar IBSCBS.");
var ensaio = new DateTimeOffset(2026, 12, 7, 15, 0, 0, TimeSpan.Zero);
Reject(() => CriarRtc(rtcRequest, rtcTax, ensaio), "Aceitou grupos futuros em produção de 2026.");
var rtcHomolog = XDocument.Parse(CriarRtc(rtcRequest, rtcTax, ensaio, 2).XmlEnvioNfe);
Check(rtcHomolog.Descendants(ns + "IBSCBS").Count() == 2 && rtcHomolog.Descendants(ns + "PIS").Count() == 2,
    "A homologação deve permitir testar o leiaute do Simples em 2026 sem remover PIS e COFINS vigentes.");

var regularRequest = NfeFixtures.Request() with
{
    Itens = [new(1, 1, 100, 0, CClassTrib: "000001")],
    Pagamentos = [new("Pix", 100)]
};
var regularTax = NfeFixtures.Tax();
regularTax.Regime = "3";
regularTax.IcmsCode = "00";
regularTax.IcmsRate = 18m;
regularTax.PisCode = regularTax.CofinsCode = "01";
regularTax.PisRate = 1.65m;
regularTax.CofinsRate = 7.60m;
var regular2026 = XDocument.Parse(CriarRtc(regularRequest, regularTax, ensaio).XmlEnvioNfe);
var regularItem = regular2026.Descendants(ns + "IBSCBS").Single();
var regularGrupo = regularItem.Element(ns + "gIBSCBS")!;
Check(regularItem.Element(ns + "CST")?.Value == "000" &&
    regularItem.Element(ns + "cClassTrib")?.Value == "000001" &&
    regularGrupo.Element(ns + "vBC")?.Value == "74.42" &&
    regularGrupo.Element(ns + "vIBS")?.Value == "0.07" &&
    regularGrupo.Element(ns + "gCBS")?.Element(ns + "vCBS")?.Value == "0.67" &&
    regular2026.Descendants(ns + "vNFTot").Single().Value == "100.00",
    "O regime regular em 2026 deve descontar os tributos da base e destacar IBS e CBS sem somá-los ao pagamento.");
var regularTotais = regular2026.Descendants(ns + "IBSCBSTot").Single();
Check(regularTotais.Element(ns + "vBCIBSCBS")?.Value == "74.42" &&
    regularTotais.Element(ns + "gIBS")?.Element(ns + "vIBS")?.Value == "0.07" &&
    regularTotais.Element(ns + "gCBS")?.Element(ns + "vCBS")?.Value == "0.67" &&
    regular2026.Descendants(ns + "ICMS00").Single().Element(ns + "vICMS")?.Value == "18.00",
    "O regime normal deve informar o ICMS CST 00 e os totalizadores regulares.");
Reject(() => CriarRtc(NfeFixtures.Request(), regularTax, ensaio), "Aceitou item do regime regular sem cClassTrib.");

regularTax.AliquotaCbsRegular = 10m;
var regularNote2027 = CriarRtc(regularRequest with { Pagamentos = [new("Pix", 108.13m)] }, regularTax, primeiroDiaObrigatorio);
var regular2027 = XDocument.Parse(regularNote2027.XmlEnvioNfe);
Check(regularNote2027.Valor == 108.13m && regular2027.Descendants(ns + "vNFTot").Single().Value == "108.13" &&
    regular2027.Descendants(ns + "ICMS00").Single().Element(ns + "vBC")?.Value == "108.13" &&
    regular2027.Descendants(ns + "gIBSCBS").Single().Element(ns + "vBC")?.Value == "80.54",
    "A nota de 2027 deve somar IBS e CBS ao pagamento e manter as bases de ICMS e IBS/CBS coerentes.");
Reject(() => CriarRtc(regularRequest, regularTax, primeiroDiaObrigatorio), "Aceitou pagamento de 2027 sem IBS e CBS.");

var hibrido = NfeFixtures.Tax();
hibrido.IcmsCode = "102";
hibrido.IcmsCode = "102";
hibrido.OptanteRegimeRegularIbsCbs = true;
hibrido.AliquotaCbsRegular = 10m;
var hibrido2027 = XDocument.Parse(CriarRtc(regularRequest with { Pagamentos = [new("Pix", 110.10m)] }, hibrido, primeiroDiaObrigatorio).XmlEnvioNfe);
Check(hibrido2027.Descendants(ns + "CRT").Single().Value == "1" &&
    hibrido2027.Descendants(ns + "tpRegimeIBSCBS").Single().Value == "1" &&
    hibrido2027.Descendants(ns + "cAtivSN").Single().Value == "01" &&
    hibrido2027.Descendants(ns + "gIBSCBS").Count() == 1 &&
    hibrido2027.Descendants(ns + "ICMSSN102").Count() == 1,
    "A opção pelo regime regular deve preservar o ICMS do Simples e gerar gIBSCBS.");

Console.WriteLine($"Fiscal checks: {checks} passed. Nenhuma chamada externa realizada.");

sealed class FiscalTestClock(DateTimeOffset instante) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => instante;
}
