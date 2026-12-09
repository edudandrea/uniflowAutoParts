using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using back.Contracts;
using back.Models;

namespace back.Services;

public static class NfeGerador
{
    private static readonly XNamespace Ns = NotaFiscalXml.Ns;
    private static readonly DateOnly InicioRtcSimples = new(2027, 1, 1);
    private static readonly DateOnly ObrigatoriedadeRtcSimples = new(2027, 3, 1);
    private const string ClassificacaoRevendaTributada = "000001";

    public static bool RtcSimplesDisponivel(string? regime, int ambiente, DateOnly data) =>
        regime == "1" && (data >= InicioRtcSimples || ambiente == 2 && data >= new DateOnly(2026, 12, 7));

    public static bool RtcSimplesObrigatoria(string? regime, DateOnly data) =>
        regime == "1" && data >= ObrigatoriedadeRtcSimples;
    public static bool RtcRegular(ConfiguracaoTributaria? tax, DateOnly data) =>
        tax?.Regime == "3" || tax is { Regime: "1", OptanteRegimeRegularIbsCbs: true } && data >= InicioRtcSimples;
    public static string Digitos(string? text) => new((text ?? "").Where(char.IsAsciiDigit).ToArray());
    public static decimal Moeda(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
    private static XElement E(string name, object? value) => new(Ns + name, value);
    private static string F(decimal value, int decimals = 2) => value.ToString("F" + decimals, CultureInfo.InvariantCulture);
    private static void Exigir(bool condition, string error) { if (!condition) throw new ArgumentException(error); }
    private static bool Texto(string? value, int min, int max) => value is not null && value.Trim().Length >= min && value.Trim().Length <= max;

    public static void ValidarEmitente(Empresas empresa, ConfiguracaoFiscal config)
    {
        Exigir(Digitos(empresa.Cnpj).Length == 14, "Cadastre o CNPJ do emitente.");
        Exigir(Texto(empresa.RazaoSocial, 2, 60) && Regex.IsMatch(Digitos(empresa.InscricaoEstadual), @"^\d{2,14}$"), "Cadastre a razao social e a inscricao estadual do emitente.");
        Exigir(empresa.Estado?.Trim().ToUpperInvariant() == "RS", "A integracao direta de emissao atende emitentes do RS.");
        ValidarEndereco(empresa.Endereco, empresa.Numero, empresa.Bairro, empresa.Cidade, config.CodigoMunicipio, empresa.Estado, empresa.Cep, "emitente");
    }

    private static void ValidarEndereco(string? rua, string? numero, string? bairro, string? cidade, string? ibge, string? uf, string? cep, string tipo)
    {
        Exigir(Texto(rua, 2, 60) && Texto(numero, 1, 60) && Texto(bairro, 2, 60) && Texto(cidade, 2, 60), $"Complete logradouro, numero, bairro e municipio do {tipo}.");
        Exigir(MunicipiosIbge.CodigoCorrespondeUf(ibge, uf?.Trim().ToUpperInvariant()), $"Informe um código IBGE de sete dígitos que corresponda à UF do {tipo}.");
        Exigir(Digitos(cep).Length == 8, $"Informe um CEP valido do {tipo}.");
    }

    private static XElement EnderecoXml(string name, string rua, string numero, string? complemento, string bairro, string cidade, string ibge, string uf, string cep)
    {
        var endereco = E(name, new object[] { E("xLgr", rua.Trim()), E("nro", numero.Trim()) });
        if (!string.IsNullOrWhiteSpace(complemento)) endereco.Add(E("xCpl", complemento.Trim()));
        endereco.Add(E("xBairro", bairro.Trim()), E("cMun", ibge), E("xMun", cidade.Trim()), E("UF", uf.Trim().ToUpperInvariant()), E("CEP", Digitos(cep)), E("cPais", "1058"), E("xPais", "BRASIL"));
        return endereco;
    }

    public static string Chave(string cnpj, DateTimeOffset emissao, int serie, int numero, string codigo)
    {
        var baseKey = "43" + emissao.ToString("yyMM", CultureInfo.InvariantCulture) + Digitos(cnpj) + "55" + serie.ToString("D3") + numero.ToString("D9") + "1" + codigo;
        Exigir(baseKey.Length == 43 && baseKey.All(char.IsAsciiDigit), "Dados invalidos para a chave da NF-e.");
        var sum = 0; var weight = 2;
        for (var i = baseKey.Length - 1; i >= 0; i--) { sum += (baseKey[i] - '0') * weight; weight = weight == 9 ? 2 : weight + 1; }
        var digit = 11 - sum % 11; if (digit >= 10) digit = 0;
        return baseKey + digit;
    }

    public static void ValidarSchema(string xml)
    {
        var schemas = new XmlSchemaSet { XmlResolver = new XmlUrlResolver() };
        var path = Path.Combine(AppContext.BaseDirectory, "Schemas", "NFe4", "nfe_v4.00.xsd");
        schemas.Add(Ns.NamespaceName, path); schemas.Compile(); schemas.XmlResolver = null;
        var errors = new List<string>();
        NotaFiscalXml.Ler(xml).Validate(schemas, (_, e) => { if (e.Severity == XmlSeverityType.Error) errors.Add(e.Message); });
        if (errors.Count > 0) throw new ArgumentException("XML fiscal invalido: " + string.Join(" ", errors.Take(4)));
    }

    public static NotaFiscal Criar(Empresas empresa, ConfiguracaoFiscal config, ConfiguracaoTributaria tax, Cliente cliente,
        IReadOnlyDictionary<int, CadastroItens> produtos, EmitirNfeRequest request, int numero, int usuarioId, X509Certificate2 cert,
        TimeProvider? relogio = null)
    {
        ValidarEmitente(empresa, config);
        var icmsNormal = tax.Regime == "3";
        var icmsCode = icmsNormal ? tax.IcmsCode : request.Csosn ?? tax.IcmsCode;
        if (request.Destinatario is { } d)
            cliente = new Cliente { Id = cliente.Id, TenantId = cliente.TenantId, Ativo = cliente.Ativo, NomeRazaoSocial = cliente.NomeRazaoSocial,
                CpfCnpj = cliente.CpfCnpj, Relacionamento = cliente.Relacionamento, IndicadorIe = (IndicadorIe)d.IndicadorIe, ConsumidorFinal = d.ConsumidorFinal, InscricaoEstadual = d.InscricaoEstadual,
                CadastroEndereco = new CadastroEndereco { Logradouro = d.Logradouro, Numero = d.Numero, Complemento = d.Complemento, Bairro = d.Bairro, Municipio = d.Municipio, CodigoIbgeMunicipio = d.CodigoMunicipio, Uf = d.Uf, Cep = d.Cep } };
        Exigir(request.Modelo == "55", "Este fluxo emite NF-e modelo 55. A NFC-e exige CSC e configuracao especifica.");
        Exigir(request.SolicitacaoId != Guid.Empty && request.Serie is >= 0 and <= 889 && numero is > 0 and <= 999999999, "Informe solicitacao, serie e numeracao validas para NF-e.");
        Exigir(config.Ambiente == request.Ambiente && config.Ambiente is 1 or 2, "O ambiente da empresa mudou. Recarregue a venda antes de emitir.");
        Exigir(Texto(request.Natureza, 1, 60), "Informe a natureza da operação de venda.");
        Exigir(tax.Regime is "1" or "3" or "4", "Este fluxo atende revenda do Simples Nacional, regime normal e MEI.");
        Exigir(icmsNormal ? icmsCode == "00" && string.IsNullOrEmpty(request.Csosn) : icmsCode is "101" or "102" or "103" or "300" or "400",
            icmsNormal ? "A revenda no regime normal exige ICMS integral (CST 00) cadastrado na tributação da empresa." :
            "O CSOSN selecionado exige parametrização de ST ou tributação adicional.");
        Exigir(tax.Regime != "4" || icmsCode is "102" or "300" or "400",
            "Para a revenda por MEI, selecione um CSOSN aplicável à operação (102, 300 ou 400).");
        var emissao = (relogio ?? TimeProvider.System).GetUtcNow().ToOffset(TimeSpan.FromHours(-3));
        var dataEmissao = DateOnly.FromDateTime(emissao.DateTime);
        var informarPisCofins = dataEmissao < InicioRtcSimples;
        var rtcRegular = RtcRegular(tax, dataEmissao);
        var somarRtc = rtcRegular && !informarPisCofins;
        if (rtcRegular)
        {
            Exigir(dataEmissao.Year is >= 2026 and <= 2028, "Atualize as regras de transição do IBS para o ano desta emissão.");
            if (somarRtc)
                Exigir(tax.AliquotaCbsRegular is > 0 and <= 100 && decimal.Round(tax.AliquotaCbsRegular.Value, 4) == tax.AliquotaCbsRegular,
                    "Configure a alíquota vigente da CBS do regime regular na tributação da empresa.");
        }
        Exigir(tax.IcmsRate is >= 0 and <= 100, "Defina a alíquota de ICMS (inclusive zero) na tributação da empresa.");
        if (informarPisCofins)
            Exigir(tax.PisRate is >= 0 and <= 100 && tax.CofinsRate is >= 0 and <= 100,
                "Defina as alíquotas de PIS e COFINS (inclusive zero) na tributação da empresa.");
        Exigir(cliente.Ativo && cliente.TenantId == empresa.Id && cliente.Relacionamento != RelacionamentoCadastro.Fornecedor, "Selecione um cliente ativo da empresa.");
        Exigir(icmsCode != "101" || cliente.IndicadorIe == IndicadorIe.Contribuinte && !cliente.ConsumidorFinal, "CSOSN 101 exige destinatario contribuinte com direito a credito. Na revisao da nota, selecione o CSOSN aplicavel a esta venda (102 para operacao tributada sem permissao de credito) ou corrija os dados fiscais do destinatario.");
        var documento = Digitos(cliente.CpfCnpj);
        Exigir(documento.Length is 11 or 14 && Texto(cliente.NomeRazaoSocial, 2, 60), "Complete o nome e CPF/CNPJ do destinatario.");
        Exigir((int)cliente.IndicadorIe is 1 or 2 or 9, "Cadastre o indicador da inscricao estadual do destinatario.");
        if (cliente.IndicadorIe == IndicadorIe.Contribuinte) Exigir(Digitos(cliente.InscricaoEstadual).Length is >= 2 and <= 14, "Cadastre a inscricao estadual do destinatario contribuinte.");
        var cadastro = cliente.CadastroEndereco;
        var endereco = cliente.Enderecos.OrderByDescending(e => e.Principal).FirstOrDefault();
        var rua = cadastro?.Logradouro ?? endereco?.Logradouro; var n = cadastro?.Numero ?? endereco?.Numero;
        var bairro = cadastro?.Bairro ?? endereco?.Bairro; var cidade = cadastro?.Municipio ?? endereco?.Municipio;
        var ibge = cadastro?.CodigoIbgeMunicipio ?? endereco?.CodigoIbgeMunicipio;
        var uf = cadastro?.Uf ?? endereco?.Uf; var cep = cadastro?.Cep ?? endereco?.Cep;
        var complemento = cadastro?.Complemento ?? endereco?.Complemento;
        ValidarEndereco(rua, n, bairro, cidade, ibge, uf, cep, "destinatario");
        var ufDiferente = !string.Equals(uf!.Trim(), empresa.Estado!.Trim(), StringComparison.OrdinalIgnoreCase);
        var naoContribuinte = cliente.IndicadorIe == IndicadorIe.NaoContribuinte;
        if (request.RetiradaNoEstabelecimento)
            Exigir(ufDiferente && documento.Length == 11 && cliente.ConsumidorFinal && naoContribuinte &&
                request.IndicadorPresenca == 1 && request.ModalidadeFrete == 9 && request.Frete == 0,
                "A retirada no estabelecimento para cliente de outra UF exige venda presencial, sem transporte, a consumidor final pessoa física não contribuinte.");
        var interestadual = ufDiferente && !request.RetiradaNoEstabelecimento;
        Exigir(!icmsNormal || !interestadual, "A revenda no regime normal com ICMS CST 00 atende operações internas no RS. A operação interestadual exige parametrização própria de ICMS.");
        Exigir(!interestadual || !naoContribuinte || cliente.ConsumidorFinal,
            "Para venda interestadual a cliente não contribuinte do ICMS, confirme a condição de consumidor final nos dados fiscais.");
        // A NT 2024.001 concentra a revenda interestadual do MEI no CFOP 6102.
        var cfop = !interestadual ? "5102" : naoContribuinte && tax.Regime != "4" ? "6108" : "6102";
        Exigir(string.IsNullOrEmpty(request.Cfop) || request.Cfop == cfop,
            "O CFOP informado pela versão anterior diverge da revenda padrão. Revise a operação antes de emitir.");
        Exigir(request.Itens is { Count: > 0 and <= 990 } && request.Itens.Select(i => i.ProdutoId).Distinct().Count() == request.Itens.Count, "Informe de 1 a 990 produtos, sem repeticoes.");
        var informarRtc = rtcRegular || RtcSimplesObrigatoria(tax.Regime, dataEmissao) || request.Itens.Any(i => !string.IsNullOrWhiteSpace(i.CClassTrib));
        var aliquotaIbs = tax.AliquotaEfetivaIbsSimples.GetValueOrDefault();
        var aliquotaCbs = tax.AliquotaEfetivaCbsSimples.GetValueOrDefault();
        if (informarRtc && !rtcRegular)
        {
            Exigir(RtcSimplesDisponivel(tax.Regime, config.Ambiente, dataEmissao),
                "O preenchimento de IBS/CBS do Simples Nacional não se aplica ao regime ou à data desta emissão.");
            Exigir(tax.AliquotaEfetivaIbsSimples is >= 0 and <= 100 && tax.AliquotaEfetivaCbsSimples is >= 0 and <= 100 &&
                decimal.Round(aliquotaIbs, 4) == aliquotaIbs && decimal.Round(aliquotaCbs, 4) == aliquotaCbs,
                "Configure as alíquotas efetivas do IBS e da CBS do Simples Nacional, inclusive quando forem zero.");
        }
        Exigir(request.Desconto >= 0 && request.Frete >= 0 && request.Despesas >= 0 && new[] { request.Desconto, request.Frete, request.Despesas }.All(v => Moeda(v) == v), "Informe descontos, frete e despesas validos em centavos.");
        Exigir(request.ModalidadeFrete is 0 or 1 or 2 or 3 or 4 or 9 && request.IndicadorPresenca is 1 or 2 or 3 or 9, "Informe modalidade de frete e presenca do comprador validas.");
        Exigir(request.ModalidadeFrete != 9 || request.Frete == 0, "Frete cobrado exige modalidade de transporte. Revise o campo de frete.");
        Exigir(new[] { request.Desconto, request.Frete, request.Despesas }.All(v => v < 10000000000000m), "Valores excedem os limites do leiaute da NF-e.");
        var brutos = new List<decimal>(); var descontos = new List<decimal>();
        foreach (var item in request.Itens)
        {
            Exigir(produtos.TryGetValue(item.ProdutoId, out var p) && p.Ativo && p.EmpresaId == empresa.Id, "Produto nao encontrado na empresa.");
            Exigir(item.Quantidade > 0 && item.Quantidade < 100000000000m && item.PrecoUnitario < 100000000000m && decimal.Round(item.Quantidade, 4) == item.Quantidade && item.PrecoUnitario > 0 && decimal.Round(item.PrecoUnitario, 10) == item.PrecoUnitario && item.DescontoPercentual is >= 0 and <= 100, "Informe quantidades, precos e descontos validos.");
            if (informarRtc)
                Exigir(item.CClassTrib == ClassificacaoRevendaTributada,
                    $"Produto {p!.Descricao}: confirme a classificação de IBS/CBS para revenda com tributação integral (000001).");
            Exigir(p!.AliquotaIpi == 0, $"Produto {p.Descricao}: configure CST/enquadramento de IPI antes de emitir operacao com IPI.");
            Exigir(Regex.IsMatch(item.Origem ?? p.OrigemMercadoria, "^[0-8]$"), $"Informe a origem fiscal do produto {p.Descricao} na revisao da venda.");
            Exigir(Regex.IsMatch(item.Ncm ?? p.NCM.ToString("D8"), @"^\d{8}$") && (item.Ncm ?? p.NCM.ToString("D8")) != "00000000", $"Cadastre o NCM de oito digitos do produto {p.Descricao}.");
            Exigir(Texto(item.Unidade ?? p.UnidadeComercial, 1, 6), $"Informe a unidade comercial do produto {p.Descricao}.");
            var bruto = Moeda(item.Quantidade * item.PrecoUnitario);
            Exigir(bruto < 10000000000000m, "Valor de item excede o limite do leiaute da NF-e.");
            brutos.Add(bruto); descontos.Add(Moeda(bruto * item.DescontoPercentual / 100));
        }
        var bases = brutos.Select((value, i) => value - descontos[i]).ToArray();
        Exigir(request.Desconto <= bases.Sum(), "O desconto geral excede o valor dos itens.");
        var descontoGeral = Ratear(request.Desconto, bases); var fretes = Ratear(request.Frete, bases); var despesas = Ratear(request.Despesas, bases);
        var total = Moeda(brutos.Sum() - descontos.Sum() - request.Desconto + request.Frete + request.Despesas);
        Exigir(total > 0 && request.Pagamentos is { Count: > 0 and <= 100 } && request.Pagamentos.All(p => p.Valor > 0 && Moeda(p.Valor) == p.Valor), "Informe pagamentos válidos em centavos.");
        NfeAssinatura.ValidarTitular(cert, Digitos(empresa.Cnpj));
        var codigo = RandomNumberGenerator.GetInt32(0, 100000000).ToString("D8");
        var chave = Chave(empresa.Cnpj!, emissao, request.Serie, numero, codigo);
        var inf = new XElement(Ns + "infNFe", new XAttribute("Id", "NFe" + chave), new XAttribute("versao", "4.00"),
            E("ide", new object[] { E("cUF", "43"), E("cNF", codigo), E("natOp", request.Natureza.Trim()), E("mod", "55"), E("serie", request.Serie), E("nNF", numero), E("dhEmi", emissao.ToString("yyyy-MM-dd'T'HH:mm:sszzz")), E("tpNF", "1"), E("idDest", interestadual ? "2" : "1"), E("cMunFG", config.CodigoMunicipio), E("tpImp", "1"), E("tpEmis", "1"), E("cDV", chave[^1]), E("tpAmb", config.Ambiente), E("finNFe", "1"), E("indFinal", cliente.ConsumidorFinal ? "1" : "0"), E("indPres", request.IndicadorPresenca), E("procEmi", "0"), E("verProc", "UniflowAutoParts-1.0") }),
            E("emit", new object[] { E("CNPJ", Digitos(empresa.Cnpj)), E("xNome", empresa.RazaoSocial.Trim()), EnderecoXml("enderEmit", empresa.Endereco!, empresa.Numero!, empresa.Complemento, empresa.Bairro!, empresa.Cidade!, config.CodigoMunicipio, "RS", empresa.Cep!), E("IE", Digitos(empresa.InscricaoEstadual)), E("CRT", tax.Regime) }));
        if (rtcRegular && tax.Regime == "1")
            inf.Element(Ns + "emit")!.Add(E("tpRegimeIBSCBS", "1"));
        if (request.IndicadorPresenca is 2 or 3 or 9)
        {
            var ide = inf.Element(Ns + "ide")!; ide.Element(Ns + "procEmi")!.AddBeforeSelf(E("indIntermed", "0"));
        }
        var dest = E("dest", new object[] { E(documento.Length == 14 ? "CNPJ" : "CPF", documento), E("xNome", config.Ambiente == 2 ? "NF-E EMITIDA EM AMBIENTE DE HOMOLOGACAO - SEM VALOR FISCAL" : cliente.NomeRazaoSocial.Trim()), EnderecoXml("enderDest", rua!, n!, complemento, bairro!, cidade!, ibge!, uf!, cep!), E("indIEDest", (int)cliente.IndicadorIe) });
        if (cliente.IndicadorIe == IndicadorIe.Contribuinte) dest.Add(E("IE", Digitos(cliente.InscricaoEstadual)));
        inf.Add(dest);
        var pisTotal = 0m; var cofinsTotal = 0m;
        var ibsSimplesTotal = 0m; var cbsSimplesTotal = 0m;
        var icmsBaseTotal = 0m; var icmsTotal = 0m;
        var rtcBaseTotal = 0m; var ibsUfTotal = 0m; var ibsMunTotal = 0m; var cbsRegularTotal = 0m;
        var pIbsUf = somarRtc ? .05m : .1m;
        var pIbsMun = somarRtc ? .05m : 0m;
        var pCbs = somarRtc ? tax.AliquotaCbsRegular!.Value : .9m;
        for (var i = 0; i < request.Itens.Count; i++)
        {
            var item = request.Itens[i]; var p = produtos[item.ProdutoId]; var desconto = descontos[i] + descontoGeral[i];
            var baseFiscal = brutos[i] - desconto + fretes[i] + despesas[i];
            var prod = E("prod", new object[] { E("cProd", p.SKU), E("cEAN", p.Ean ?? "SEM GTIN"), E("xProd", p.Descricao.Trim()), E("NCM", item.Ncm ?? p.NCM.ToString("D8")) });
            if (p.CEST > 0) prod.Add(E("CEST", p.CEST.ToString("D7")));
            prod.Add(E("CFOP", cfop), E("uCom", item.Unidade ?? p.UnidadeComercial), E("qCom", F(item.Quantidade, 4)), E("vUnCom", F(item.PrecoUnitario, 10)), E("vProd", F(brutos[i])), E("cEANTrib", p.Ean ?? "SEM GTIN"), E("uTrib", item.Unidade ?? p.UnidadeComercial), E("qTrib", F(item.Quantidade, 4)), E("vUnTrib", F(item.PrecoUnitario, 10)));
            if (fretes[i] > 0) prod.Add(E("vFrete", F(fretes[i]))); if (desconto > 0) prod.Add(E("vDesc", F(desconto))); if (despesas[i] > 0) prod.Add(E("vOutro", F(despesas[i]))); prod.Add(E("indTot", "1"));
            var origem = item.Origem ?? p.OrigemMercadoria;
            var icmsRate = tax.IcmsRate!.Value / 100;
            var vIcms = icmsNormal ? Moeda(baseFiscal * icmsRate) : 0;
            var baseIcms = icmsNormal ? baseFiscal : 0;
            decimal vPis = 0, vCofins = 0;
            XElement? pis = null, cofins = null;
            if (informarPisCofins)
            {
                var baseContribuicoes = baseFiscal - vIcms;
                pis = Contribuicao("PIS", tax.PisCode, tax.PisRate!.Value, baseContribuicoes, out vPis);
                cofins = Contribuicao("COFINS", tax.CofinsCode, tax.CofinsRate!.Value, baseContribuicoes, out vCofins);
                pisTotal += vPis;
                cofinsTotal += vCofins;
            }
            var baseRtc = Math.Max(0, baseFiscal - vIcms - vPis - vCofins);
            if (somarRtc && icmsNormal)
                baseRtc = Moeda(baseFiscal * (1 - icmsRate) / (1 + icmsRate * (pIbsUf + pIbsMun + pCbs) / 100));
            var vIbsUf = Moeda(baseRtc * pIbsUf / 100);
            var vIbsMun = Moeda(baseRtc * pIbsMun / 100);
            var vCbs = Moeda(baseRtc * pCbs / 100);
            var valorItem = baseFiscal + (somarRtc ? vIbsUf + vIbsMun + vCbs : 0);
            if (somarRtc && icmsNormal)
            {
                baseIcms = valorItem;
                vIcms = Moeda(baseIcms * icmsRate);
                baseRtc = Math.Max(0, baseFiscal - vIcms);
            }
            var icms = icmsNormal
                ? E("ICMS00", new object[] { E("orig", origem), E("CST", "00"), E("modBC", "3"), E("vBC", F(baseIcms)), E("pICMS", F(tax.IcmsRate.Value, 4)), E("vICMS", F(vIcms)) })
                : E(icmsCode == "101" ? "ICMSSN101" : "ICMSSN102", new object[] { E("orig", origem), E("CSOSN", icmsCode) });
            if (icmsCode == "101") icms.Add(E("pCredSN", F(tax.IcmsRate.Value, 4)), E("vCredICMSSN", F(Moeda(valorItem * icmsRate))));
            icmsBaseTotal += baseIcms;
            icmsTotal += vIcms;
            var imposto = E("imposto", E("ICMS", icms));
            imposto.Add(pis, cofins);
            var det = new XElement(Ns + "det", new XAttribute("nItem", i + 1), prod, imposto);
            var codigoFabricante = p.Codfabricante != 0
                ? p.Codfabricante.ToString(CultureInfo.InvariantCulture)
                : p.CodigoProdutoXml?.Trim();
            if (!string.IsNullOrWhiteSpace(codigoFabricante))
                det.Add(E("infAdProd", $"Código do fabricante: {codigoFabricante}"));
            if (rtcRegular)
            {
                if (tax.Regime == "1") prod.Add(E("cAtivSN", "01"));
                rtcBaseTotal += baseRtc;
                ibsUfTotal += vIbsUf;
                ibsMunTotal += vIbsMun;
                cbsRegularTotal += vCbs;
                imposto.Add(E("IBSCBS", new object[] { E("CST", "000"), E("cClassTrib", item.CClassTrib),
                    E("gIBSCBS", new object[] { E("vBC", F(baseRtc)),
                        E("gIBSUF", new object[] { E("pIBSUF", F(pIbsUf, 4)), E("vIBSUF", F(vIbsUf)) }),
                        E("gIBSMun", new object[] { E("pIBSMun", F(pIbsMun, 4)), E("vIBSMun", F(vIbsMun)) }),
                        E("vIBS", F(vIbsUf + vIbsMun)),
                        E("gCBS", new object[] { E("pCBS", F(pCbs, 4)), E("vCBS", F(vCbs)) }) }) }));
                det.Add(E("vItem", F(valorItem)));
            }
            else if (informarRtc)
            {
                var ibsSimples = Moeda(baseFiscal * aliquotaIbs / 100);
                var cbsSimples = Moeda(baseFiscal * aliquotaCbs / 100);
                ibsSimplesTotal += ibsSimples;
                cbsSimplesTotal += cbsSimples;
                prod.Add(E("cAtivSN", "01"));
                imposto.Add(E("IBSCBS", new object[] { E("CST", ClassificacaoRevendaTributada[..3]), E("cClassTrib", item.CClassTrib),
                    E("gTribSN", new object[] {
                        E("gIBSSN", new object[] { E("pIBSSN", F(aliquotaIbs, 4)), E("vIBSSN", F(ibsSimples)) }),
                        E("gCBSSN", new object[] { E("pCBSSN", F(aliquotaCbs, 4)), E("vCBSSN", F(cbsSimples)) })
                    })
                }));
                det.Add(E("vItem", F(baseFiscal)));
            }
            inf.Add(det);
        }
        var totalComRtc = total + (somarRtc ? ibsUfTotal + ibsMunTotal + cbsRegularTotal : 0);
        Exigir(request.Pagamentos.Sum(p => p.Valor) == totalComRtc, $"Os pagamentos devem corresponder ao total da NF-e ({F(totalComRtc)}).");
        var totals = E("ICMSTot", new object[] { E("vBC", "0.00"), E("vICMS", "0.00"), E("vICMSDeson", "0.00"), E("vFCP", "0.00"), E("vBCST", "0.00"), E("vST", "0.00"), E("vFCPST", "0.00"), E("vFCPSTRet", "0.00"), E("vProd", F(brutos.Sum())), E("vFrete", F(request.Frete)), E("vSeg", "0.00"), E("vDesc", F(descontos.Sum() + request.Desconto)), E("vII", "0.00"), E("vIPI", "0.00"), E("vIPIDevol", "0.00"), E("vPIS", F(pisTotal)), E("vCOFINS", F(cofinsTotal)), E("vOutro", F(request.Despesas)), E("vNF", F(total)) });
        var totalXml = E("total", totals);
        if (rtcRegular)
        {
            totals.Element(Ns + "vBC")!.Value = F(icmsBaseTotal);
            totals.Element(Ns + "vICMS")!.Value = F(icmsTotal);
            totalXml.Add(E("IBSCBSTot", new object[] {
                E("vBCIBSCBS", F(rtcBaseTotal)),
                E("gIBS", new object[] { TotalRegular("gIBSUF", "vIBSUF", ibsUfTotal), TotalRegular("gIBSMun", "vIBSMun", ibsMunTotal),
                    E("vIBS", F(ibsUfTotal + ibsMunTotal)), E("vCredPres", "0.00"), E("vCredPresCondSus", "0.00") }),
                TotalRegular("gCBS", "vCBS", cbsRegularTotal, creditoPresumido: true)
            }), E("vNFTot", F(totalComRtc)));
        }
        else if (informarRtc)
        {
            totalXml.Add(E("IBSCBSTot", new object[] { E("vBCIBSCBS", "0.00"),
                E("gTribSN", new object[] { E("vIBSSN", F(ibsSimplesTotal)), E("vCBSSN", F(cbsSimplesTotal)) }) }),
                E("vNFTot", F(total)));
        }
        inf.Add(totalXml, E("transp", E("modFrete", request.ModalidadeFrete)));
        var pag = E("pag", "");
        foreach (var payment in request.Pagamentos)
        {
            var tPag = payment.Forma switch { "Pix" or "Pix (estatico)" => "20", "Dinheiro" => "01", "Cartão de crédito" => "03", "Cartão de débito" => "04", "Boleto" => "15", "Transferência" => "18", _ => throw new ArgumentException("Forma de pagamento nao suportada na NF-e.") };
            var detPag = E("detPag", new object[] { E("indPag", "0"), E("tPag", tPag), E("vPag", F(payment.Valor)) });
            if (tPag is "03" or "04") detPag.Add(E("card", E("tpIntegra", "2")));
            pag.Add(detPag);
        }
        inf.Add(pag);
        if (!string.IsNullOrWhiteSpace(request.Observacoes)) { Exigir(request.Observacoes.Length <= 500, "Observacoes devem ter ate 500 caracteres."); inf.Add(E("infAdic", E("infCpl", request.Observacoes.Trim()))); }
        var xml = NfeAssinatura.Assinar(new XElement(Ns + "NFe", inf), "infNFe", cert);
        ValidarSchema(xml);
        return new NotaFiscal { EmpresaId = empresa.Id, Numero = numero.ToString(), Serie = request.Serie.ToString(), Emissao = emissao.UtcDateTime, Cliente = cliente.NomeRazaoSocial, DocumentoCliente = documento, Tipo = "NFe", Ambiente = config.Ambiente, Situacao = "Processando", ChaveAcesso = chave, Valor = totalComRtc, Xml = xml, XmlEnvioNfe = xml, UsuarioEmissorId = usuarioId, SolicitacaoId = request.SolicitacaoId,
            Itens = request.Itens.Select(i => new NotaFiscalItem { ProdutoId = i.ProdutoId, Quantidade = i.Quantidade, PrecoUnitario = i.PrecoUnitario, CustoUnitario = produtos[i.ProdutoId].Custo }).ToList() };
    }

    private static XElement TotalRegular(string grupo, string campo, decimal valor, bool creditoPresumido = false)
    {
        var element = E(grupo, new object[] { E("vDif", "0.00"), E("vDevTrib", "0.00"), E(campo, F(valor)) });
        if (creditoPresumido) element.Add(E("vCredPres", "0.00"), E("vCredPresCondSus", "0.00"));
        return element;
    }

    private static XElement Contribuicao(string name, string cst, decimal rate, decimal value, out decimal tax)
    {
        Exigir(Regex.IsMatch(cst ?? "", "^(0[1-9]|49|5[0-6]|6[0-7]|7[0-5]|98|99)$") && cst != "03", $"CST de {name} exige tributacao por quantidade ou nao e suportado.");
        tax = cst is "04" or "05" or "06" or "07" or "08" or "09" ? 0 : Moeda(value * rate / 100);
        var group = E(name + (cst is "01" or "02" ? "Aliq" : cst is "04" or "05" or "06" or "07" or "08" or "09" ? "NT" : "Outr"), E("CST", cst));
        if (!group.Name.LocalName.EndsWith("NT")) group.Add(E("vBC", F(value)), E("p" + name, F(rate, 4)), E("v" + name, F(tax)));
        return E(name, group);
    }

    private static decimal[] Ratear(decimal total, decimal[] bases)
    {
        var result = new decimal[bases.Length]; var remaining = total; var weight = bases.Sum();
        for (var i = 0; i < bases.Length; i++) { result[i] = i == bases.Length - 1 ? remaining : weight == 0 ? 0 : Moeda(remaining * bases[i] / weight); remaining -= result[i]; weight -= bases[i]; }
        return result;
    }
}
