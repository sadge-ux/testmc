package pl.sadge.ae2unlimit.mixin;

import net.minecraft.world.item.ItemStack;
import org.spongepowered.asm.mixin.Mixin;
import org.spongepowered.asm.mixin.injection.At;
import org.spongepowered.asm.mixin.injection.Redirect;
import org.spongepowered.asm.mixin.injection.ModifyConstant;
import org.spongepowered.asm.mixin.injection.Constant;
import appeng.api.storage.cells.IBasicCellItem;

/**
 * Removes AE2 19.2.20's hard-coded 63-type cap from BasicCellInventory.
 * The cell's byte capacity and bytes-per-type accounting remain unchanged,
 * so the available bytes still determine the practical maximum.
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
    private int sadge$removeCellDeclared63Limit(IBasicCellItem cell, ItemStack stack) {
        // Use the largest signed int; the cell's actual byte budget remains the limiting factor.
        return Integer.MAX_VALUE;
    }

    @ModifyConstant(
            method = "<init>",
            constant = @Constant(intValue = 63),
            require = 1
    )
    private int sadge$removeInventory63Clamp(int original) {
        return Integer.MAX_VALUE;
    }
}
