using back.Contracts;
using back.Data;
using back.Models;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace back.Controllers;

[ApiController]
[Route("api/enderecos")]
public class EnderecosController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyCollection<CadastroEnderecoResponse>>> Listar(
        [FromQuery] int empresaId,
        [FromQuery] string? busca,
        CancellationToken cancellationToken)
    {
        if (empresaId <= 0)
            return BadRequest("EmpresaId e obrigatorio.");

        var query = EnderecosComFornecedores(empresaId).AsNoTracking();
        var termo = TextoOuNull(busca)?.ToLowerInvariant();
        if (termo is not null)
        {
            var cep = ApenasDigitos(termo);
            query = query.Where(endereco =>
                endereco.Nome.ToLower().Contains(termo) ||
                endereco.Logradouro.ToLower().Contains(termo) ||
                endereco.Bairro.ToLower().Contains(termo) ||
                endereco.Municipio.ToLower().Contains(termo) ||
                (cep != "" && endereco.Cep.Contains(cep)));
        }

        var enderecos = await query
            .OrderByDescending(endereco => endereco.Ativo)
            .ThenBy(endereco => endereco.Logradouro)
            .ToListAsync(cancellationToken);

        return Ok(enderecos.Select(ToResponse).ToArray());
    }

    [HttpPost]
    public async Task<ActionResult<CadastroEnderecoResponse>> Criar(
        CriarCadastroEnderecoRequest request, CancellationToken cancellationToken)
    {
        if (request.EmpresaId <= 0)
            return BadRequest("EmpresaId e obrigatorio.");

        if (!await db.Empresas.AnyAsync(empresa => empresa.Id == request.EmpresaId, cancellationToken))
            return NotFound("Empresa nao encontrada.");

        var cep = ApenasDigitos(request.Cep);
        if (Validar(request, cep) is { } erro)
            return BadRequest(erro);

        var endereco = new CadastroEndereco { EmpresaId = request.EmpresaId, CriadoEm = DateTime.UtcNow };
        Aplicar(endereco, request, cep);
        db.CadastroEnderecos.Add(endereco);
        await db.SaveChangesAsync(cancellationToken);

        return Created($"/api/enderecos/{endereco.Id}", ToResponse(endereco));
    }

    [HttpPut("{id:long}")]
    public async Task<ActionResult<CadastroEnderecoResponse>> Atualizar(
        long id, CriarCadastroEnderecoRequest request, CancellationToken cancellationToken)
    {
        if (request.EmpresaId <= 0)
            return BadRequest("EmpresaId e obrigatorio.");

        var endereco = await EnderecosComFornecedores(request.EmpresaId)
            .SingleOrDefaultAsync(endereco => endereco.Id == id, cancellationToken);
        if (endereco is null)
            return NotFound("Endereço não encontrado.");

        var cep = ApenasDigitos(request.Cep);
        if (Validar(request, cep) is { } erro)
            return BadRequest(erro);

        Aplicar(endereco, request, cep);
        endereco.AtualizadoEm = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        return Ok(ToResponse(endereco));
    }

    private IQueryable<CadastroEndereco> EnderecosComFornecedores(int empresaId) =>
        db.CadastroEnderecos.Where(endereco => endereco.EmpresaId == empresaId)
            .Include(endereco => endereco.Clientes.Where(cliente => cliente.TenantId == empresaId &&
                (cliente.Relacionamento == RelacionamentoCadastro.Fornecedor ||
                 cliente.Relacionamento == RelacionamentoCadastro.Ambos)));

    private static string? Validar(CriarCadastroEnderecoRequest request, string cep)
    {
        if (string.IsNullOrWhiteSpace(request.Nome) || string.IsNullOrWhiteSpace(request.Logradouro))
            return "Nome e logradouro sao obrigatorios.";

        return cep.Length == 8 ? null : "CEP deve conter 8 digitos.";
    }

    private static void Aplicar(CadastroEndereco endereco, CriarCadastroEnderecoRequest request, string cep)
    {
        endereco.Nome = request.Nome.Trim();
        endereco.Cep = cep;
        endereco.Logradouro = request.Logradouro.Trim();
        endereco.Numero = TextoOuNull(request.Numero) ?? "S/N";
        endereco.Complemento = TextoOuNull(request.Complemento);
        endereco.Bairro = TextoOuNull(request.Bairro) ?? "";
        endereco.CodigoIbgeMunicipio = TextoOuNull(request.CodigoIbgeMunicipio) ?? "0000000";
        endereco.Municipio = TextoOuNull(request.Municipio) ?? "";
        endereco.Uf = request.Uf.Trim().ToUpperInvariant();
        endereco.Pais = TextoOuNull(request.Pais) ?? "Brasil";
        endereco.Referencia = TextoOuNull(request.Referencia);
        endereco.Ativo = request.Ativo;
    }

    private static CadastroEnderecoResponse ToResponse(CadastroEndereco endereco) =>
        new(
            endereco.Id,
            endereco.EmpresaId,
            endereco.Nome,
            endereco.Cep,
            endereco.Logradouro,
            endereco.Numero,
            endereco.Complemento,
            endereco.Bairro,
            endereco.CodigoIbgeMunicipio,
            endereco.Municipio,
            endereco.Uf,
            endereco.Pais,
            endereco.Referencia,
            endereco.Ativo,
            endereco.Clientes.OrderBy(cliente => cliente.NomeRazaoSocial)
                .Select(cliente => new FornecedorEnderecoResponse(cliente.Id, cliente.NomeRazaoSocial, cliente.CpfCnpj))
                .ToArray());

    private static string ApenasDigitos(string value) => new(value.Where(char.IsDigit).ToArray());

    private static string? TextoOuNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
