import { ActionForm } from "@/components/action-form";
import { ContentFields } from "@/components/content-fields";
import { createResource } from "@/lib/actions";
import { loadActiveTerms, loadAll, type Schemas } from "@/lib/api";

export const metadata = { title: "Novo caso de teste" };

export default async function NewResourcePage() {
  const [categories, activeTerms] = await Promise.all([
    loadAll<Schemas["CategorySummary"]>("/api/v1/taxonomies/test-case-library/categories?includeUnpublished=false", "categoryId"),
    loadActiveTerms(),
  ]);

  return (
    <>
      <h1>Novo caso de teste</h1>
      {categories.length === 0 ? (
        <p className="alert">Nenhuma categoria publicável. Peça a um administrador editorial para criar uma.</p>
      ) : (
        <ActionForm action={createResource} submit="Criar rascunho">
          <label>
            Categoria
            <select name="categoryId" required>
              {categories.map((category) => <option key={category.categoryId} value={category.categoryId}>{category.name}</option>)}
            </select>
          </label>
          <ContentFields activeTerms={activeTerms} />
        </ActionForm>
      )}
    </>
  );
}
