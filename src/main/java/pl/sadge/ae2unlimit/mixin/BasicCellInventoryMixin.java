package pl.sadge.ae2unlimit.mixin;

import appeng.api.storage.cells.IBasicCellItem;
import net.minecraft.world.item.ItemStack;
import org.spongepowered.asm.mixin.Mixin;
import org.spongepowered.asm.mixin.injection.At;
import org.spongepowered.asm.mixin.injection.Constant;
import org.spongepowered.asm.mixin.injection.ModifyConstant;
import org.spongepowered.asm.mixin.injection.Redirect;

/**
 * Removes the two type-count restrictions applied by AE2 19.2.20 when
 * constructing BasicCellInventory. Cell byte capacity remains unchanged.
 */
@Mixin(targets = "appeng.me.cells.BasicCellInventory")
public abstract class BasicCellInventoryMixin {

    @Redirect(
            method = "<init>",
            at = @At(
                    value = "INVOKE",
                    target = "Lappeng/api/storage/cells/IBasicCellItem;getTotalTypes(Lnet/minecraft/world/item/ItemStack;)I"
            ),
            require = 1
    )
    private int sadge$removeDeclaredTypeLimit(IBasicCellItem cell, ItemStack stack) {
        return Integer.MAX_VALUE;
    }

    @ModifyConstant(
            method = "<init>",
            constant = @Constant(intValue = 63),
            require = 1
    )
    private int sadge$removeHardCodedTypeLimit(int original) {
        return Integer.MAX_VALUE;
    }
}
