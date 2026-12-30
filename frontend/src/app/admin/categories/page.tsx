import { ActionForm } from "@/components/action-form";
import { saveCategory } from "@/lib/actions";
import { loadAll, type Schemas } from "@/lib/api";

export const metadata = { title: "Categorias" };

type Category = Schemas["CategoryAdminResponse"];

export default async function CategoriesPage() {
  const categories = await loadAll<Category>(
    "/api/v1/taxonomies/test-case-library/categories?includeUnpublished=true",
    "categoryId",
  );

  return (
    <>
      <h1>Categorias</h1>
      <section className="card">
        <h2>Nova categoria</h2>
        <CategoryForm categories={categories} />
      </section>
      {categories.map((category) => (
        <section key={category.categoryId} className="card">
          <h2>{category.name}</h2>
          <CategoryForm category={category} categories={categories} />
        </section>
      ))}
    </>
  );
}

function CategoryForm({ category, categories }: { category?: Category; categories: Category[] }) {
  const parentId = category?.parentCategoryId;
  const parentMissing = parentId && !categories.some((item) => item.categoryId === parentId);

  return (
    <ActionForm action={saveCategory} submit={category ? "Salvar" : "Criar categoria"}>
      {/* Salvar uma categoria atualiza a página inteira: a chave impede que um ETag novo acompanhe campos antigos. */}
      <div key={category?.etag} className="stack">
        <input type="hidden" name="categoryId" value={category?.categoryId ?? ""} />
        <input type="hidden" name="etag" value={category?.etag ?? ""} />
        <div className="row">
          <label>
            Nome
            <input name="name" required maxLength={100} defaultValue={category?.name} />
          </label>
          <label>
            Slug
            <input name="slug" required maxLength={100} pattern="[a-z0-9]+(-[a-z0-9]+)*" defaultValue={category?.slug} />
          </label>
          <label>
            Categoria-pai
            <select name="parentCategoryId" defaultValue={category?.parentCategoryId ?? ""}>
              <option value="">Nenhuma</option>
              {/* A lista pode mudar durante a leitura das páginas; sem a mãe atual, salvar tornaria a filha uma raiz. */}
              {parentMissing && <option value={parentId}>Categoria-pai atual</option>}
              {categories
                .filter((item) => item.categoryId !== category?.categoryId)
                .map((item) => <option key={item.categoryId} value={item.categoryId}>{item.name}</option>)}
            </select>
          </label>
        </div>
        <label className="check">
          <input type="checkbox" name="isPublishable" defaultChecked={category?.isPublishable ?? true} />
          Publicável
        </label>
      </div>
    </ActionForm>
  );
}
